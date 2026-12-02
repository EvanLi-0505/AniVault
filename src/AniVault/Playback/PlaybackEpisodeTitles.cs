using System.Globalization;
using System.Text.RegularExpressions;

namespace AniVault.Playback;

internal static partial class PlaybackEpisodeTitles
{
    internal static bool IsNumberOnly(string? title, int number)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return true;
        }

        var match = GenericNumber().Match(title.Trim());
        return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture,
            out var parsed) && parsed == number;
    }

    internal static string? Find(PlaybackEpisode episode, IReadOnlyDictionary<int, string> known,
        IReadOnlyList<PlaybackResult> alternatives)
    {
        if (episode.Number is not { } number || !IsNumberOnly(episode.Title, number))
        {
            return episode.Title;
        }

        if (known.TryGetValue(number, out var title) && !IsNumberOnly(title, number))
        {
            return title;
        }

        foreach (var result in alternatives)
        {
            var matches = result.Episodes.Where(candidate => candidate.Number == number).Take(2).ToArray();
            if (matches.Length == 1 && !IsNumberOnly(matches[0].Title, number))
            {
                return matches[0].Title;
            }
        }

        return null;
    }

    [GeneratedRegex(@"^(?:第\s*|EP(?:ISODE)?\s*)?([0-9]+)\s*(?:[集话話])?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GenericNumber();
}
