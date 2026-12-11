using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using AniVault.Playback;

namespace AniVault.Metadata;

internal static class BilibiliDanmakuCatalog
{
    internal sealed record Entry(long MediaId, string[] Titles);
    private sealed record Snapshot(Entry[] Entries);

    private static readonly Lazy<Entry[]> Bundled = new(() =>
    {
        using var resource = typeof(BilibiliDanmakuCatalog).Assembly
            .GetManifestResourceStream("AniVault.Resources.bilibili-anime-catalog.json.gz")!;
        using var input = new GZipStream(resource, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<Snapshot>(input)?.Entries ?? [];
    });

    internal static long? FindMediaId(string title, IReadOnlyList<string> aliases)
        => FindMediaId(title, aliases, Bundled.Value);

    internal static long? FindMediaId(string title, IReadOnlyList<string> aliases, IEnumerable<Entry> entries)
    {
        var primary = PlaybackTitleSearch.SeasonTitle(title);
        var primaryKey = PlaybackTitleSearch.MatchKey(title);
        var aliasKeys = aliases.Select(PlaybackTitleSearch.SeasonTitle)
            .Where(alias => alias.Series.Length > 0 && alias.Season == primary.Season)
            .ToHashSet();
        var bestRank = int.MaxValue;
        var best = new HashSet<long>();
        var counts = new Dictionary<long, int>();
        foreach (var entry in entries)
        {
            counts[entry.MediaId] = counts.GetValueOrDefault(entry.MediaId) + 1;
            var titles = entry.Titles.Select(PlaybackTitleSearch.SeasonTitle).ToArray();
            var seasons = titles.Where(key => key.Season.HasValue).Select(key => key.Season).Distinct().ToArray();
            if (seasons.Length > 1 || primary.Season is { } expected && seasons is [var actual] && expected != actual)
            {
                continue;
            }

            // An unnumbered alias shared with a sequel cannot identify its season on its own.
            var usable = seasons is [> 1] && primary.Season is null
                ? entry.Titles.Take(1) : entry.Titles.AsEnumerable();
            var sameSeason = titles.Contains(primary) || primary.Season == 1 && seasons.Length == 0
                && titles.Contains((primary.Series, null));
            var rank = usable.Any(name => PlaybackTitleSearch.MatchKey(name) == primaryKey) ? 0
                : sameSeason && (primary.Season is not null || seasons is not [> 1]) ? 1
                : titles.Any(key => aliasKeys.Contains(key) && (key.Season is not null || seasons is not [> 1])) ? 2
                : int.MaxValue;
            if (rank == int.MaxValue || rank > bestRank)
            {
                continue;
            }
            if (rank < bestRank)
            {
                best.Clear();
                bestRank = rank;
            }
            best.Add(entry.MediaId);
        }
        // A single Bilibili entry may combine multiple cours, each with its own local numbering.
        return best.Count == 1 && counts[best.Single()] == 1 ? best.Single() : null;
    }

    internal static Dictionary<int, long> ReadEpisodes(JsonElement season)
    {
        if (!season.TryGetProperty("episodes", out var entries) || entries.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var matches = new Dictionary<int, long>();
        var ambiguous = new HashSet<int>();
        foreach (var entry in entries.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("title", out var title)
                || title.ValueKind != JsonValueKind.String || !TryReadEpisodeNumber(title.GetString()!, out var number)
                || !entry.TryGetProperty("cid", out var cidValue) || cidValue.ValueKind != JsonValueKind.Number
                || !cidValue.TryGetInt64(out var cid) || cid <= 0)
            {
                continue;
            }
            if (!matches.TryAdd(number, cid) && matches[number] != cid)
            {
                ambiguous.Add(number);
            }
        }
        foreach (var number in ambiguous)
        {
            matches.Remove(number);
        }
        return matches;
    }

    private static bool TryReadEpisodeNumber(string title, out int number)
    {
        var normalized = title.Normalize(NormalizationForm.FormKC).Trim().AsSpan();
        if (normalized.Length >= 3 && normalized[0] == '第' && normalized[^1] is '集' or '话' or '話')
        {
            normalized = normalized[1..^1].Trim();
        }
        return int.TryParse(normalized, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;
    }
}
