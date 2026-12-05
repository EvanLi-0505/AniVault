using System.Runtime.InteropServices;
using System.Text;

namespace AniVault.Playback;

internal static class PlaybackTitleSearch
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

    internal static string? ChineseKeyword(string title)
    {
        var prefix = string.Concat(title.TakeWhile(IsHan).Take(4));
        return prefix.Length == 4 && prefix.Length < title.Length ? prefix : null;
    }

    private static bool HasKana(string title)
        => title.Any(character => character is >= '\u3040' and <= '\u30ff');

    private static bool IsHan(char character) => character is >= '\u3400' and <= '\u9fff';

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
