using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace AniVault.Playback;

internal static partial class PlaybackTitleSearch
{
    private const uint TraditionalChinese = 0x04000000;
    private const uint SimplifiedChinese = 0x02000000;
    private const int MaxSearchTerms = 4;

    internal static IEnumerable<string> Terms(string title, IReadOnlyList<string> aliases, string? keyword = null)
    {
        // Query variants keep their original spelling. Short keywords only discover candidates.
        var candidates = new[] { title, ToTraditional(title) }
            .Concat(aliases.Where(HasKana))
            .Concat(aliases.SelectMany(alias => new[] { alias, ToTraditional(alias) }))
            .Concat(keyword is null ? [] : new[] { ToTraditional(keyword), keyword });

        return candidates.Where(term => term.Length is > 0 and <= 250)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxSearchTerms);
    }

    internal static string MatchKey(string title)
    {
        var normalized = title.Normalize(NormalizationForm.FormKC);
        return string.Concat(ToTraditional(normalized).Where(char.IsLetterOrDigit)).ToUpperInvariant();
    }

    internal static (string Series, int? Season) SeasonTitle(string title)
    {
        var key = MatchKey(title);
        var suffix = WrittenSeason().Match(key);
        if (!suffix.Success && (key.Any(character => character is >= '\u3040' and <= '\u9fff')
            || SeparatedNumber().IsMatch(title.Normalize(NormalizationForm.FormKC).TrimEnd())))
        {
            suffix = BareSeason().Match(key);
        }
        if (!suffix.Success)
        {
            return (key, null);
        }

        var numeral = suffix.Groups["number"].Value;
        var number = int.TryParse(numeral, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed : "一二三四五六七八九十".IndexOf(numeral, StringComparison.Ordinal) + 1;
        return (suffix.Groups["series"].Value, number);
    }

    internal static IEnumerable<(PlaybackPlaylist Playlist, int Rank)> RankMatches(string title,
        IReadOnlyList<string> aliases, IEnumerable<PlaybackPlaylist> candidates)
    {
        var key = MatchKey(title);
        var primary = SeasonTitle(title);
        var aliasKeys = aliases.Select(SeasonTitle)
            .Where(alias => alias.Series.Length > 0 && (primary.Season is null || alias.Season == primary.Season))
            .ToHashSet();

        foreach (var candidate in candidates.DistinctBy(playlist => playlist.Id))
        {
            var candidateKey = SeasonTitle(candidate.Title);
            if (key.Length > 0 && MatchKey(candidate.Title) == key)
            {
                yield return (candidate, 0);
            }
            else if (primary.Series.Length > 0 && primary == candidateKey)
            {
                yield return (candidate, 1);
            }
            else if (aliasKeys.Contains(candidateKey))
            {
                yield return (candidate, 2);
            }
        }
    }

    internal static string? ChineseKeyword(string title)
    {
        var prefix = string.Concat(title.TakeWhile(IsHan).Take(4));
        return prefix.Length == 4 && prefix.Length < title.Length ? prefix : null;
    }

    private static bool HasKana(string title)
        => title.Any(character => character is >= '\u3040' and <= '\u30ff');

    private static bool IsHan(char character) => character is >= '\u3400' and <= '\u9fff';

    [GeneratedRegex(@"^(?<series>.+?)(?:第(?<number>[1-9][0-9]?|[一二三四五六七八九十])[季期]|SEASON(?<number>[1-9][0-9]?))$", RegexOptions.CultureInvariant, 500)]
    private static partial Regex WrittenSeason();

    [GeneratedRegex(@"^(?<series>.{2,}?)(?<![0-9])(?<number>[1-9])$", RegexOptions.CultureInvariant, 500)]
    private static partial Regex BareSeason();

    [GeneratedRegex(@"\s[1-9]$", RegexOptions.CultureInvariant, 500)]
    private static partial Regex SeparatedNumber();

    internal static string ToSimplified(string value) => MapChinese(value, SimplifiedChinese);

    private static string ToTraditional(string value) => MapChinese(value, TraditionalChinese);

    private static string MapChinese(string value, uint mapping)
    {
        if (!value.Any(IsHan))
        {
            return value;
        }

        var length = LCMapStringEx("zh-TW", mapping, value, -1, null, 0, IntPtr.Zero, IntPtr.Zero, 0);
        if (length == 0)
        {
            return value;
        }

        var result = new StringBuilder(length);
        return LCMapStringEx("zh-TW", mapping, value, -1, result, length, IntPtr.Zero, IntPtr.Zero, 0) > 0
            ? result.ToString()
            : value;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength,
        [Out] StringBuilder? destination, int destinationLength, IntPtr version, IntPtr reserved, nint sortHandle);
}
