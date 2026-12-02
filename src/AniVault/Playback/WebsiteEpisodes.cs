using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AniVault.Playback;

internal static partial class WebsiteEpisodes
{
    private const int MaxPageBytes = 2 * 1024 * 1024;
    private sealed record Website(Uri Site, string Details, Regex Titles, Regex Episodes, Regex? NativePath = null);

    private static readonly IReadOnlyDictionary<PlaybackProvider, Website> Sites = new Dictionary<PlaybackProvider, Website>
    {
        [PlaybackProvider.Sakura] = new(new("https://www.yinhuadm.xyz/"), "v/{0}.html", SakuraTitles(), SakuraEpisodes(), SakuraNativePath()),
        [PlaybackProvider.SakuraOne] = new(new("https://yhdm.one/"), "vod/{0}.html", SakuraOneTitles(), SakuraOneEpisodes(), SakuraOneNativePath()),
        [PlaybackProvider.Fengche] = new(new("https://m.fcdm.org.cn/"), "p/{0}/", FengcheTitles(), FengcheEpisodes(), FengcheNativePath()),
        [PlaybackProvider.Jibi] = new(new("https://www.jibi.cc/"), "index.php/vod/detail/id/{0}.html", CmsTitles(), CmsEpisodes(), CmsNativePath()),
        [PlaybackProvider.Fanqie] = new(new("https://www.fqdm.cc/"), "index.php/vod/detail/id/{0}.html", CmsTitles(), CmsEpisodes(), CmsNativePath()),
        [PlaybackProvider.Senzhiwu] = new(new("https://senfun.in/"), "voddetail/{0}.html", SenTitles(), SenEpisodes()),
        [PlaybackProvider.Haixing] = new(new("https://www.haixingdmx.com/"), "view/{0}.html", StarTitles(), StarEpisodes()),
        [PlaybackProvider.Qisefan] = new(new("https://www.7sefun.top/"), "voddetail/{0}.html", SevenTitles(), SevenEpisodes()),
    };

    internal static bool Supports(PlaybackProvider provider) => Sites.ContainsKey(provider);
    internal static bool HasDirectLines(PlaybackProvider provider) => Sites.TryGetValue(provider, out var site) && site.NativePath is not null;

    internal static async Task<PlaybackResult> SearchAsync(HttpClient client, PlaybackSource source, string title,
        IReadOnlyList<string> aliases, CancellationToken ct)
    {
        var site = Sites[source.Provider];
        var prefix = title.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var terms = aliases.Prepend(title);
        if (prefix is { Length: >= 2 })
        {
            terms = terms.Append(prefix);
        }
        PlaybackPlaylist[] matches = [];
        foreach (var term in terms.Distinct(StringComparer.OrdinalIgnoreCase).Take(4))
        {
            if (source.BuildBrowserLink(term) is not { } address || !IsOnSite(site, address))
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
        if (id.Length is < 1 or > 16 || !id.All(char.IsAsciiHexDigit))
        {
            return [];
        }

        var site = Sites[provider];
        var html = await ReadPageAsync(client, new Uri(site.Site, string.Format(CultureInfo.InvariantCulture, site.Details, id)), ct);
        return site.Episodes.Matches(html)
            .Where(match => match.Groups["id"].Value == id)
            .Select(match => new
            {
                Number = int.TryParse(match.Groups["number"].Value, CultureInfo.InvariantCulture, out var number) ? number : 0,
                Url = new Uri(site.Site, match.Groups["path"].Value),
                Line = match.Groups["line"].Value,
            })
            .Where(row => row.Number > 0)
            .GroupBy(row => row.Number)
            .OrderBy(group => group.Key)
            .Take(150)
            .Select(group => new PlaybackEpisode(group.Key.ToString(CultureInfo.InvariantCulture), group.First().Url, group.Key,
                site.NativePath is not null ? group.DistinctBy(row => row.Url).Take(12)
                    .Select(row => new PlaybackStream(row.Url, row.Line, provider)).ToArray() : []))
            .ToArray();
    }

    internal static async Task<Uri?> ResolveAsync(HttpClient client, PlaybackProvider provider, Uri page, CancellationToken ct)
    {
        var site = Sites[provider];
        if (site.NativePath is not { } path || !IsOnSite(site, page) || page.Query.Length != 0 || page.Fragment.Length != 0)
        {
            return null;
        }

        var match = path.Match(page.AbsolutePath);
        if (!match.Success)
        {
            return null;
        }

        if (provider == PlaybackProvider.SakuraOne)
        {
            var endpoint = new Uri(site.Site, $"_get_plays/{match.Groups["id"].Value}/ep{match.Groups["number"].Value}");
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(MaxPageBytes, ct);
            using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            var addresses = PlaybackCatalog.ArrayItems(data.RootElement, "video_plays")
                .Select(item => ReadDirectUrl(item, "play_data")).OfType<Uri>().Distinct().Take(12).ToArray();
            return await PreferReachableStreamAsync(client, site.Site, addresses, ct);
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
        var pending = addresses.Select(address => ProbeStreamAsync(client, site, address, timeout.Token)).ToList();
        while (pending.Count > 0)
        {
            var done = await Task.WhenAny(pending);
            pending.Remove(done);
            if (await done is { } reachable)
            {
                timeout.Cancel();
                return reachable;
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
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return null;
        }
    }

    private static bool IsOnSite(Website site, Uri page) =>
        page.Scheme == Uri.UriSchemeHttps && page.Host == site.Site.Host && page.IsDefaultPort && page.UserInfo.Length == 0;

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
