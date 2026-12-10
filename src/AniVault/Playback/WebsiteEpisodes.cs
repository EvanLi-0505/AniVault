using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using AniVault.Metadata;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AniVault.Playback;

internal static partial class WebsiteEpisodes
{
    private const int MaxPageBytes = 2 * 1024 * 1024;
    private sealed record Website(string Details, Regex Titles, Regex Episodes, Regex? NativePath = null);

    private static readonly IReadOnlyDictionary<PlaybackProvider, Website> Sites = new Dictionary<PlaybackProvider, Website>
    {
        [PlaybackProvider.Sakura] = new("v/{0}.html", SakuraTitles(), SakuraEpisodes(), SakuraNativePath()),
        [PlaybackProvider.SakuraOne] = new("vod/{0}.html", SakuraOneTitles(), SakuraOneEpisodes(), SakuraOneNativePath()),
        [PlaybackProvider.Fengche] = new("p/{0}/", FengcheTitles(), FengcheEpisodes(), FengcheNativePath()),
        [PlaybackProvider.Jibi] = new("index.php/vod/detail/id/{0}.html", CmsTitles(), CmsEpisodes(), CmsNativePath()),
        [PlaybackProvider.Fanqie] = new("index.php/vod/detail/id/{0}.html", CmsTitles(), CmsEpisodes(), CmsNativePath()),
        [PlaybackProvider.Senzhiwu] = new("voddetail/{0}.html", SenTitles(), SenEpisodes()),
        [PlaybackProvider.Haixing] = new("view/{0}.html", StarTitles(), StarEpisodes()),
        [PlaybackProvider.Qisefan] = new("voddetail/{0}.html", SevenTitles(), SevenEpisodes()),
        [PlaybackProvider.Mutefun] = new("voddetail/{0}.html", SevenTitles(), MutefunEpisodes()),
        [PlaybackProvider.Dida] = new("detail/{0}.html", DidaTitles(), DidaEpisodes()),
    };

    internal static bool Supports(PlaybackProvider provider) => Sites.ContainsKey(provider);
    internal static bool HasDirectLines(PlaybackProvider provider) => Sites.TryGetValue(provider, out var site) && site.NativePath is not null;

    internal static async Task<PlaybackResult> SearchAsync(HttpClient client, PlaybackSource source, string title,
        IReadOnlyList<string> aliases, Func<PlaybackPlaylist, CancellationToken, Task<IReadOnlyList<PlaybackEpisode>>> loadDetails,
        CancellationToken ct, int? requiredEpisode)
    {
        var site = Sites[source.Provider];
        var prefix = title.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var matches = new List<PlaybackPlaylist>();
        foreach (var term in PlaybackTitleSearch.Terms(title, aliases,
                     PlaybackTitleSearch.ChineseKeyword(title) ?? (prefix is { Length: >= 2 } ? prefix : null)))
        {
            if (source.Provider == PlaybackProvider.Mutefun)
            {
                matches.AddRange(await SearchMutefunAsync(client, source, term, ct));
            }
            else if (source.BuildBrowserLink(term) is { } address)
            {
                var html = await ReadPageAsync(client, address, ct);
                matches.AddRange(site.Titles.Matches(html).Take(24).Select(match => new PlaybackPlaylist(
                    match.Groups["id"].Value, WebUtility.HtmlDecode(match.Groups["title"].Value).Trim())));
            }
            else
            {
                break;
            }
            if (PlaybackTitleSearch.RankMatches(title, aliases, matches).Any())
            {
                break;
            }
        }

        return await PlaybackCatalog.LoadExactMatchAsync(source, title, aliases, matches.DistinctBy(match => match.Id).ToArray(),
            loadDetails, ct, requiredEpisode);
    }

    private static async Task<IReadOnlyList<PlaybackPlaylist>> SearchMutefunAsync(HttpClient client, PlaybackSource source,
        string term, CancellationToken ct)
    {
        var endpoint = new Uri(source.WebsiteOrigin!, $"index.php/ajax/suggest?mid=1&wd={Uri.EscapeDataString(term)}");
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        using var document = await PlaybackCatalog.ReadJsonAsync(client, request, ct);
        return PlaybackCatalog.ArrayItems(document.RootElement, "list")
            .Select(row => (Id: PlaybackCatalog.PositiveNumber(row, "id"), Title: PlaybackCatalog.StringProperty(row, "name")))
            .Where(row => row.Id is not null && row.Title is { Length: > 0 })
            .Take(24).Select(row => new PlaybackPlaylist(row.Id!.Value.ToString(CultureInfo.InvariantCulture), row.Title!)).ToArray();
    }

    internal static async Task<IReadOnlyList<PlaybackEpisode>> GetEpisodesAsync(HttpClient client, PlaybackSource source,
        string id, CancellationToken ct)
    {
        if (id.Length is < 1 or > 16 || !id.All(char.IsAsciiHexDigit))
        {
            return [];
        }

        var site = Sites[source.Provider];
        var origin = source.WebsiteOrigin!;
        var html = await ReadPageAsync(client, new Uri(origin, string.Format(CultureInfo.InvariantCulture, site.Details, id)), ct);
        return site.Episodes.Matches(html)
            .Where(match => match.Groups["id"].Value == id)
            .Select(match => new
            {
                Number = int.TryParse(match.Groups["number"].Value, CultureInfo.InvariantCulture, out var number) ? number : 0,
                Url = new Uri(origin, match.Groups["path"].Value),
                Line = match.Groups["line"].Value,
            })
            .Where(row => row.Number > 0)
            .GroupBy(row => row.Number)
            .OrderBy(group => group.Key)
            .Take(150)
            .Select(group => new PlaybackEpisode(group.Key.ToString(CultureInfo.InvariantCulture), group.First().Url, group.Key,
                site.NativePath is not null ? group.DistinctBy(row => row.Url).Take(12)
                    .Select(row => new PlaybackStream(row.Url, row.Line, source.Provider)).ToArray() : []))
            .ToArray();
    }

    internal static async Task<Uri?> ResolveAsync(HttpClient client, PlaybackSource source, Uri page, CancellationToken ct)
    {
        var site = Sites[source.Provider];
        if (site.NativePath is not { } path || page.Query.Length != 0 || page.Fragment.Length != 0)
        {
            return null;
        }

        var match = path.Match(page.AbsolutePath);
        if (!match.Success)
        {
            return null;
        }

        if (source.Provider == PlaybackProvider.SakuraOne)
        {
            var origin = source.WebsiteOrigin!;
            var endpoint = new Uri(origin, $"_get_plays/{match.Groups["id"].Value}/ep{match.Groups["number"].Value}");
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(MaxPageBytes, ct);
            using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            var addresses = PlaybackCatalog.ArrayItems(data.RootElement, "video_plays")
                .Select(item => ReadDirectUrl(item, "play_data")).OfType<Uri>().Distinct().Take(12).ToArray();
            return await PreferReachableStreamAsync(client, origin, addresses, ct);
        }

        var html = await ReadPageAsync(client, page, ct);
        var player = PublicPlayerData().Match(html);
        if (!player.Success)
        {
            return null;
        }
        using var document = JsonDocument.Parse(player.Groups["json"].Value);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("encrypt", out var encoding)
            || encoding.ValueKind != JsonValueKind.Number || !encoding.TryGetInt32(out var mode) || mode != 0)
        {
            return null;
        }

        return ReadDirectUrl(root, "url");
    }

    private static Uri? ReadDirectUrl(JsonElement item, string name) =>
        PlaybackCatalog.TryHttpsUrl(PlaybackCatalog.StringProperty(item, name)) is { HostNameType: UriHostNameType.Dns, IsLoopback: false } url
        && PlaybackCatalog.IsDirectMedia(url)
            ? url : null;

    private static async Task<Uri?> PreferReachableStreamAsync(HttpClient client, Uri site, IReadOnlyList<Uri> addresses,
        CancellationToken ct)
    {
        if (addresses.Count <= 1)
        {
            return addresses.FirstOrDefault();
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        foreach (var address in addresses.Take(3))
        {
            using var probe = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            probe.CancelAfter(TimeSpan.FromMilliseconds(900));
            if (await ProbeStreamAsync(client, site, address, probe.Token) is { } reachable)
            {
                return reachable;
            }
            if (timeout.IsCancellationRequested)
            {
                break;
            }
        }

        ct.ThrowIfCancellationRequested();
        return addresses[0];
    }

    private static async Task<Uri?> ProbeStreamAsync(HttpClient client, Uri site, Uri address, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.Referrer = site;
            request.Headers.Range = new RangeHeaderValue(0, 2047);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType is "text/html" or "application/json")
            {
                return null;
            }
            if (!address.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
            {
                return address;
            }

            using var body = await response.Content.ReadAsStreamAsync(ct);
            var prefix = new byte[10];
            var read = await body.ReadAtLeastAsync(prefix, prefix.Length, throwOnEndOfStream: false, cancellationToken: ct);
            var offset = prefix.AsSpan(0, read).StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }) ? 3 : 0;
            return prefix.AsSpan(offset, read - offset).StartsWith("#EXTM3U"u8) ? address : null;
        }
        catch (Exception ex) when (ex is not ProviderAccessException && ex is
            (HttpRequestException or IOException or OperationCanceledException))
        {
            return null;
        }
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

    [GeneratedRegex("""<a\s+class="module-play-list-link"[^>]*\shref="(?<path>/p/(?<id>[0-9]+)-(?<line>[0-9]+)-(?<number>[0-9]+)\.html)"[^>]*>""",
        RegexOptions.CultureInvariant, 300)]
    private static partial Regex SakuraEpisodes();

    [GeneratedRegex("""<a\s+title="(?<title>[^"]+)"\s+href="/p/(?<id>[0-9]+)/" """, RegexOptions.CultureInvariant, 300)]
    private static partial Regex FengcheTitles();

    [GeneratedRegex("""<a\s+href="(?<path>/v/(?<id>[0-9]+)-(?<line>[0-9]+)-(?<number>[0-9]+)/)"\s+onclick="play\(this\)" """,
        RegexOptions.CultureInvariant, 300)]
    private static partial Regex FengcheEpisodes();

    [GeneratedRegex("""<a\s+href="/vod/(?<id>[0-9]+)\.html"[^>]*\stitle="(?<title>[^"]+)"[^>]*>""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex SakuraOneTitles();

    [GeneratedRegex("""<a[^>]*\shref=['"](?<path>/vod-play/(?<id>[0-9]+)/ep(?<number>[0-9]+)\.html)['"][^>]*>""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex SakuraOneEpisodes();

    [GeneratedRegex("""class="module-card-item-title"[^>]*>\s*<a\s+href="/index\.php/vod/detail/id/(?<id>[0-9]+)\.html"[^>]*>\s*(?:<strong>)?(?<title>[^<]+)""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex CmsTitles();

    [GeneratedRegex("""<a\s+class="module-play-list-link"[^>]*\shref="(?<path>/index\.php/vod/play/id/(?<id>[0-9]+)/sid/(?<line>[0-9]+)/nid/(?<number>[0-9]+)\.html)"[^>]*>""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex CmsEpisodes();

    [GeneratedRegex("""class="module-card-item-title"[^>]*>\s*<a\s+href="/voddetail/(?<id>[0-9]+)\.html"[^>]*>\s*(?:<strong>)?(?<title>[^<]+)""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex SenTitles();

    [GeneratedRegex("""<a\s+class="module-play-list-link"[^>]*\shref="(?<path>/vodwatch/(?<id>[0-9]+)/ep(?<number>[0-9]+)\.html)"[^>]*>""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex SenEpisodes();

    [GeneratedRegex("""<a\s+href="/view/(?<id>[a-f0-9]+)\.html"\s+title="(?<title>[^"]+)"[^>]*>""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex StarTitles();

    [GeneratedRegex("""<a\s+href="(?<path>/play/(?<id>[a-f0-9]+)-[0-9]+-[0-9]+\.html)"\s+title="第\s*(?<number>[0-9]+)[集话話]"[^>]*>""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex StarEpisodes();

    [GeneratedRegex("""<a\s+class="video-wrapper"\s+href="/voddetail/(?<id>[0-9]+)\.html"[^>]*>\s*<img[^>]*\salt="(?<title>[^"]+)"[^>]*>""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex SevenTitles();

    [GeneratedRegex("""<a\s+href="(?<path>/vodplay/(?<id>[0-9]+)-[0-9]+-(?<number>[0-9]+)\.html)"\s+title="第\s*[0-9]+[集话話]"[^>]*>""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex SevenEpisodes();

    [GeneratedRegex("""<a[^>]*\shref="(?<path>/vodplay/(?<id>[0-9]+)-(?<line>[0-9]+)-(?<number>[0-9]+)\.html)"[^>]*>\s*(?:<span[^>]*>\s*)?(?:第\s*[0-9]+\s*[集话話]|[0-9]+)\s*(?:</span>\s*)?</a>""",
        RegexOptions.CultureInvariant, 300)]
    private static partial Regex MutefunEpisodes();

    [GeneratedRegex("""<a\s+class="searchkey"\s+href="/detail/(?<id>[0-9]+)\.html"[^>]*>(?<title>[^<]+)</a>""",
        RegexOptions.CultureInvariant, 300)]
    private static partial Regex DidaTitles();

    [GeneratedRegex("""<a[^>]*\shref="(?<path>/play/(?<id>[0-9]+)-(?<line>[0-9]+)-(?<number>[0-9]+)\.html)"[^>]*>\s*第\s*[0-9]+\s*[集话話]\s*</a>""",
        RegexOptions.CultureInvariant, 300)]
    private static partial Regex DidaEpisodes();

    [GeneratedRegex("""\bplayer_aaaa\s*=\s*(?<json>\{[^\r\n<>]*\})\s*;?\s*</script>""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex PublicPlayerData();

    [GeneratedRegex("""\A/p/[0-9]+-[0-9]+-[0-9]+\.html\z""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex SakuraNativePath();

    [GeneratedRegex("""\A/v/[0-9]+-[0-9]+-[0-9]+/\z""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex FengcheNativePath();

    [GeneratedRegex("""\A/vod-play/(?<id>[0-9]+)/ep(?<number>[0-9]+)\.html\z""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex SakuraOneNativePath();

    [GeneratedRegex("""\A/index\.php/vod/play/id/[0-9]+/sid/[0-9]+/nid/[0-9]+\.html\z""", RegexOptions.CultureInvariant, 300)]
    private static partial Regex CmsNativePath();
}
