using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static AniVault.Playback.PlaybackCatalog;

namespace AniVault.Playback;

internal static partial class GirigiriPlayback
{
    private const string SearchPath = "api.php/Vod/get_list?offset=0&limit=24&vod_name=";

    public static async Task<PlaybackResult> SearchAsync(HttpClient client, PlaybackSource source, string title,
        IReadOnlyList<string> knownAliases, CancellationToken ct)
    {
        var phrase = title.Split(['，', ',', '、', '。', '！', '？'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .LastOrDefault(part => part.Length >= 4);
        var heading = SeasonTitle(title);
        var aliases = heading.Season is { } season
            ? knownAliases.Where(alias => SeasonTitle(alias).Season == season).ToArray()
            : knownAliases;
        var terms = PlaybackTitleSearch.Terms(title, aliases, PlaybackTitleSearch.ChineseKeyword(title) ?? phrase);
        if (heading.Season is not null)
        {
            var chineseSeries = aliases.Prepend(title).Select(name => SeasonTitle(name).Series)
                .FirstOrDefault(series => series.Length >= 4 &&
                    series.Take(2).All(character => character is >= '\u3400' and <= '\u9fff'));
            if (chineseSeries is not null)
            {
                // The short query discovers candidates across spelling and spacing differences.
                // Only the full series key and season can select a work automatically.
                terms = terms.Prepend(PlaybackTitleSearch.ToSimplified(chineseSeries[..2]))
                    .Distinct(StringComparer.OrdinalIgnoreCase).Take(4);
            }
        }

        var matches = new List<PlaybackPlaylist>();
        foreach (var term in terms)
        {
            foreach (var match in await SearchTitlesAsync(client, source, term, ct))
            {
                if (matches.All(previous => previous.Id != match.Id))
                {
                    matches.Add(match);
                }
            }
            if (ExactMatches(title, aliases, matches, SeasonKey).Length > 0)
            {
                break;
            }
        }
        return await LoadExactMatchAsync(source, title, aliases, matches,
            (id, token) => GetEpisodesAsync(client, source, id, token), ct, SeasonKey);
    }

    private static string SeasonKey(string title)
    {
        var (series, season) = SeasonTitle(title);
        return season is { } number ? FormattableString.Invariant($"{series}#{number}") : series;
    }

    private static (string Series, int? Season) SeasonTitle(string title)
    {
        var key = PlaybackTitleSearch.MatchKey(title);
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
            ? parsed
            : "一二三四五六七八九十".IndexOf(numeral, StringComparison.Ordinal) + 1;
        return (suffix.Groups["series"].Value, number);
    }

    private static async Task<PlaybackPlaylist[]> SearchTitlesAsync(HttpClient client, PlaybackSource source, string title, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(source.ApiOrigin!), SearchPath + Uri.EscapeDataString(title)));
        using var response = await ReadJsonAsync(client, request, ct);
        if (response.RootElement.ValueKind != JsonValueKind.Object || !response.RootElement.TryGetProperty("info", out var info))
        {
            throw new JsonException("Expected girigiri search results.");
        }

        return ArrayItems(info, "rows")
            .Where(row => PositiveNumber(row, "vod_id") is not null && StringProperty(row, "vod_name") is { Length: > 0 })
            .Select(row => new PlaybackPlaylist(PositiveNumber(row, "vod_id")!.Value.ToString(CultureInfo.InvariantCulture),
                StringProperty(row, "vod_name")!)).DistinctBy(row => row.Id).Take(24).ToArray();
    }

    public static async Task<IReadOnlyList<PlaybackEpisode>> GetEpisodesAsync(HttpClient client, PlaybackSource source, string id, CancellationToken ct)
    {
        if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var subjectId) || subjectId <= 0)
        {
            return [];
        }

        var site = source.WebsiteOrigin!;
        var html = await ReadPageAsync(client, new Uri(site, $"GV{subjectId}/"), ct);
        var tab = LineTabs().Match(html);
        var names = tab.Success ? LineName().Matches(tab.Groups[1].Value)
            .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value).Trim()).ToArray() : [];
        var episodes = new SortedDictionary<int, List<PlaybackStream>>();
        foreach (Match link in EpisodeLink().Matches(html))
        {
            if (link.Groups[1].Value != id || !int.TryParse(link.Groups[2].Value, out var line)
                || line < 1 || line > 12 || !int.TryParse(link.Groups[3].Value, out var number) || number < 1)
            {
                continue;
            }

            if (!episodes.TryGetValue(number, out var streams))
            {
                streams = [];
                episodes.Add(number, streams);
            }

            var label = line <= names.Length && names[line - 1].Length > 0 ? names[line - 1] : line.ToString(CultureInfo.InvariantCulture);
            streams.Add(new PlaybackStream(new Uri(site, $"playGV{subjectId}-{line}-{number}/"), label, PlaybackProvider.Girigiri));
        }

        return episodes.Take(150).Select(pair => new PlaybackEpisode(
            pair.Key.ToString(CultureInfo.InvariantCulture), pair.Value[0].Url, pair.Key, pair.Value.Distinct().ToArray())).ToArray();
    }

    public static async Task<Uri?> ResolveAsync(HttpClient client, Uri page, CancellationToken ct)
    {
        if (page.Query.Length != 0 || page.Fragment.Length != 0 || !PlaybackPath().IsMatch(page.AbsolutePath))
        {
            return null;
        }

        var html = await ReadPageAsync(client, page, ct);
        var playerData = PlayerData().Match(html);
        if (!playerData.Success)
        {
            return null;
        }

        using var document = JsonDocument.Parse(playerData.Groups[1].Value);
        var root = document.RootElement;
        var value = StringProperty(root, "url");
        if (value is null || !root.TryGetProperty("encrypt", out var encoding) || !encoding.TryGetInt32(out var mode))
        {
            return null;
        }

        // Read the URL encoding used by the public player. No scripts or cookies are executed.
        try
        {
            value = mode switch
            {
                0 => value,
                1 => Uri.UnescapeDataString(value),
                2 => Uri.UnescapeDataString(Encoding.UTF8.GetString(Convert.FromBase64String(value))),
                _ => null,
            };
        }
        catch (FormatException)
        {
            return null;
        }

        return TryHttpsUrl(value) is { } address && IsDirectMedia(address) ? address : null;
    }

    private static async Task<string> ReadPageAsync(HttpClient client, Uri url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("text/html");
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    [GeneratedRegex(@"^(?<series>.+?)(?:第(?<number>[1-9][0-9]?|[一二三四五六七八九十])[季期]|SEASON(?<number>[1-9][0-9]?))$", RegexOptions.CultureInvariant, 500)]
    private static partial Regex WrittenSeason();

    [GeneratedRegex(@"^(?<series>.{2,}?)(?<![0-9])(?<number>[1-9])$", RegexOptions.CultureInvariant, 500)]
    private static partial Regex BareSeason();

    [GeneratedRegex(@"\s[1-9]$", RegexOptions.CultureInvariant, 500)]
    private static partial Regex SeparatedNumber();

    [GeneratedRegex("""class="anthology-tab[^"]*">\s*<div[^>]*>(.*?)</div>""", RegexOptions.Singleline, 500)]
    private static partial Regex LineTabs();

    [GeneratedRegex("""<a\b[^>]*>(?:<i\b[^>]*></i>)?\s*(.*?)<span\b""", RegexOptions.Singleline, 500)]
    private static partial Regex LineName();

    [GeneratedRegex("""href="/playGV(\d+)-(\d+)-(\d+)/"[^>]*>\s*\d+\s*</a>""", RegexOptions.CultureInvariant, 500)]
    private static partial Regex EpisodeLink();

    [GeneratedRegex("""^/playGV\d+-\d+-\d+/$""", RegexOptions.CultureInvariant, 500)]
    private static partial Regex PlaybackPath();

    [GeneratedRegex("""\bplayer_aaaa\s*=\s*(\{[^<]{1,15000}?\})\s*;?\s*</script>""", RegexOptions.CultureInvariant, 500)]
    private static partial Regex PlayerData();
}
