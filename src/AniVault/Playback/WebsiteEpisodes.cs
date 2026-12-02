using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace AniVault.Playback;

internal static partial class WebsiteEpisodes
{
    private const int MaxPageBytes = 2 * 1024 * 1024;
    private sealed record Website(Uri Site, string Details, Regex Titles, Regex Episodes);
    private static readonly Website Sakura = new(new Uri("https://www.yinhuadm.xyz/"), "v/{0}.html", SakuraTitles(), SakuraEpisodes());
    private static readonly Website Fengche = new(new Uri("https://m.fcdm.org.cn/"), "p/{0}/", FengcheTitles(), FengcheEpisodes());

    internal static bool Supports(PlaybackProvider provider) => provider is PlaybackProvider.Sakura or PlaybackProvider.Fengche;
    private static Website SiteFor(PlaybackProvider provider) => provider == PlaybackProvider.Sakura ? Sakura : Fengche;

    internal static async Task<PlaybackResult> SearchAsync(HttpClient client, PlaybackSource source, string title,
        IReadOnlyList<string> aliases, CancellationToken ct)
    {
        var site = SiteFor(source.Provider);
        var prefix = title.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var terms = aliases.Prepend(title);
        if (prefix is { Length: >= 2 })
        {
            terms = terms.Append(prefix);
        }
        PlaybackPlaylist[] matches = [];
        foreach (var term in terms.Distinct(StringComparer.OrdinalIgnoreCase).Take(4))
        {
            if (source.BuildBrowserLink(term) is not { } address)
            {
                break;
            }
            var html = await ReadPageAsync(client, address, ct);
            matches = site.Titles.Matches(html).Take(24).Select(match => new PlaybackPlaylist(
                    match.Groups["id"].Value, WebUtility.HtmlDecode(match.Groups["title"].Value).Trim()))
                .DistinctBy(match => match.Id).ToArray();
            if (matches.Length > 0)
            {
                break;
            }
        }

        return await PlaybackCatalog.LoadExactMatchAsync(source, title, aliases, matches,
            (id, token) => GetEpisodesAsync(client, source.Provider, id, token), ct);
    }

    internal static async Task<IReadOnlyList<PlaybackEpisode>> GetEpisodesAsync(HttpClient client, PlaybackProvider provider,
        string id, CancellationToken ct)
    {
        if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var series) || series <= 0)
        {
            return [];
        }

        var site = SiteFor(provider);
        var html = await ReadPageAsync(client, new Uri(site.Site, string.Format(CultureInfo.InvariantCulture, site.Details, series)), ct);
        return site.Episodes.Matches(html)
            .Where(match => match.Groups["id"].Value == id && int.TryParse(match.Groups["number"].Value, out _))
            .Select(match =>
            {
                var path = match.Groups["path"].Value;
                var number = int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture);
                return new PlaybackEpisode(number.ToString(CultureInfo.InvariantCulture), new Uri(site.Site, path), number);
            })
            .Where(episode => episode.Number > 0)
            .DistinctBy(episode => episode.Number)
            .Take(150)
            .OrderBy(episode => episode.Number)
            .ToArray();
    }

    private static async Task<string> ReadPageAsync(HttpClient client, Uri address, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.Accept.ParseAdd("text/html");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxPageBytes, ct);
        return await response.Content.ReadAsStringAsync(ct);
    }

    [GeneratedRegex("""class="module-card-item-title"[^>]*>\s*<a\s+href="/v/(?<id>[0-9]+)\.html"[^>]*>\s*(?:<strong>)?(?<title>[^<]+)""",
        RegexOptions.CultureInvariant, 300)]
    private static partial Regex SakuraTitles();

    [GeneratedRegex("""<a\s+class="module-play-list-link"[^>]*\shref="(?<path>/p/(?<id>[0-9]+)-[0-9]+-(?<number>[0-9]+)\.html)"[^>]*>""",
        RegexOptions.CultureInvariant, 300)]
    private static partial Regex SakuraEpisodes();

    [GeneratedRegex("""<a\s+title="(?<title>[^"]+)"\s+href="/p/(?<id>[0-9]+)/" """, RegexOptions.CultureInvariant, 300)]
    private static partial Regex FengcheTitles();

    [GeneratedRegex("""<a\s+href="(?<path>/v/(?<id>[0-9]+)-[0-9]+-(?<number>[0-9]+)/)"\s+onclick="play\(this\)" """,
        RegexOptions.CultureInvariant, 300)]
    private static partial Regex FengcheEpisodes();
}
