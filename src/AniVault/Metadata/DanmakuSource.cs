using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using AniVault.Models;
using AniVault.Playback;
using AniVault.Services;
using Microsoft.Extensions.Caching.Memory;

namespace AniVault.Metadata;

internal sealed record DanDanCredentials(string AppId, string AppSecret)
{
    private const string Key = "playback.danmaku.dandanCredentials";

    public static async Task<DanDanCredentials?> ReadAsync(ISecureSettingsService store, CancellationToken ct = default)
    {
        var raw = await store.GetAsync(Key, ct).ConfigureAwait(false);
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }
        try { return JsonSerializer.Deserialize<DanDanCredentials>(raw); }
        catch (JsonException) { return null; }
    }

    public static Task SaveAsync(ISecureSettingsService store, DanDanCredentials? credentials)
        => store.SetAsync(Key, credentials is null ? null : JsonSerializer.Serialize(credentials));
}

internal sealed partial class DanmakuSource(IHttpClientFactory clients, IPlaybackCatalog catalog, ISettingsService settings,
    ISecureSettingsService secrets) : IDanmakuSource, IDisposable
{
    internal const string ClientName = "danmaku";
    private static readonly Uri DanDanOrigin = new("https://api.dandanplay.net/");
    private static readonly Regex EpisodeNumber = new(@"^(?:第\s*|EP(?:ISODE)?\.?\s*)?(\d+)\s*(?:[话話集回 :：-]|$)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.NonBacktracking, TimeSpan.FromMilliseconds(100));
    private readonly MemoryCache _automatic = new(new MemoryCacheOptions { SizeLimit = 16 * 1024 * 1024 });
    private readonly SemaphoreSlim _lookupGate = new(1);

    public Task RememberBilibiliAsync(NativePlaybackQueue queue, NativePlaybackEntry entry, long cid, CancellationToken ct)
        => cid > 0 && BilibiliKey(queue, entry) is { } key
            ? settings.SetAsync(key, cid.ToString(CultureInfo.InvariantCulture), ct) : Task.CompletedTask;

    public async Task<Stream> FetchBilibiliAsync(long cid, CancellationToken ct)
    {
        if (cid <= 0 || !await catalog.IsEnabledAsync().ConfigureAwait(false))
        {
            throw new InvalidOperationException("Online viewing is disabled or the episode ID is invalid.");
        }
        using var client = clients.CreateClient(ClientName);
        return AsStream(await FetchCidAsync(client, cid, ct).ConfigureAwait(false));
    }

    public async Task<Stream?> FetchForEpisodeAsync(NativePlaybackQueue queue, NativePlaybackEntry entry, bool includeRelated,
        CancellationToken ct, PlaybackProvider activeProvider = PlaybackProvider.None)
    {
        if (queue.IsOffline || !await catalog.IsEnabledAsync().ConfigureAwait(false)
            || !await settings.GetBoolAsync(SettingKeys.OnlineSearchEnabled, SettingKeys.DefaultOnlineSearchEnabled, ct).ConfigureAwait(false))
        {
            return null;
        }
        var cid = FindBilibiliCid(entry.Episode.Url);
        if (BilibiliKey(queue, entry) is { } savedKey && long.TryParse(
            await settings.GetAsync(savedKey, ct).ConfigureAwait(false), out var saved) && saved > 0)
        {
            cid = saved;
        }
        var bili = cid is null ? BilibiliPage(entry.Episode.Url) : null;
        var searchable = entry.Episode.Number is > 0 && queue.Title.Length is > 0 and <= 200;
        if (cid is null && bili is null && !searchable)
        {
            return null;
        }
        await _lookupGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            using var client = clients.CreateClient(ClientName);
            if (bili is { } page)
            {
                if (!_automatic.TryGetValue(page, out cid))
                {
                    cid = await ResolveBilibiliPageAsync(client, page, ct).ConfigureAwait(false);
                    Cache(page, cid, cid.HasValue ? TimeSpan.FromHours(2) : TimeSpan.FromMinutes(10));
                }
                if (cid is null)
                {
                    return null;
                }
            }
            if (cid is { } known)
            {
                return AsStream(await FetchCachedCidAsync(client, known, ct).ConfigureAwait(false));
            }

            if (activeProvider is PlaybackProvider.Xifan or PlaybackProvider.Girigiri)
            {
                var xml = await FetchMatchedBilibiliAsync(client, queue, entry.Episode.Number!.Value, ct).ConfigureAwait(false);
                return xml is null ? null : AsStream(xml);
            }

            var credentials = await DanDanCredentials.ReadAsync(secrets, ct).ConfigureAwait(false);
            if (credentials is null)
            {
                return null;
            }
            var key = (Title: Normalize(queue.Title), entry.Episode.Number, credentials.AppId, includeRelated);
            if (!_automatic.TryGetValue(key, out byte[]? data))
            {
                data = await FetchDanDanAsync(client, credentials, queue, entry.Episode.Number!.Value, includeRelated, ct).ConfigureAwait(false);
                Cache(key, data, data is null ? TimeSpan.FromMinutes(10) : TimeSpan.FromHours(2), data?.Length ?? 0);
            }
            return data is null ? null : AsStream(data);
        }
        finally { _lookupGate.Release(); }
    }

    internal static long? FindBilibiliCid(Uri url)
    {
        if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps || !url.IsDefaultPort
            || !string.IsNullOrEmpty(url.UserInfo))
        {
            return null;
        }
        if (url.IdnHost == "comment.bilibili.com" && url.AbsolutePath.EndsWith(".xml", StringComparison.Ordinal)
            && long.TryParse(url.AbsolutePath.AsSpan(1, url.AbsolutePath.Length - 5), out var fromPath) && fromPath > 0)
        {
            return fromPath;
        }
        if (url.IdnHost is not ("www.bilibili.com" or "bilibili.com" or "api.bilibili.com"))
        {
            return null;
        }
        return PositiveQuery(url, "cid");
    }

    private static string? BilibiliKey(NativePlaybackQueue queue, NativePlaybackEntry entry)
        => queue.LibraryId is > 0 and var id && entry.Episode.Number is > 0 and var episode
            ? FormattableString.Invariant($"playback.danmaku.cid.{id}.{episode}") : null;

    private static long? PositiveQuery(Uri url, string key)
    {
        var prefix = key + "=";
        var matches = url.Query.TrimStart('?').Split('&')
            .Where(part => part.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 && long.TryParse(matches[0].AsSpan(prefix.Length), CultureInfo.InvariantCulture, out var value)
            && value > 0 ? value : null;
    }

    private sealed record BiliPage(Uri Request, long Id, bool IsEpisode);

    private static BiliPage? BilibiliPage(Uri link)
    {
        if (!link.IsAbsoluteUri || link.Scheme != Uri.UriSchemeHttps || !link.IsDefaultPort || !string.IsNullOrEmpty(link.UserInfo)
            || link.IdnHost is not ("www.bilibili.com" or "bilibili.com"))
        {
            return null;
        }
        var path = link.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (path is ["video", var bv] && bv.StartsWith("BV", StringComparison.Ordinal) && bv.Length == 12
            && bv.All(char.IsAsciiLetterOrDigit))
        {
            return new(new($"https://api.bilibili.com/x/player/pagelist?bvid={bv}"), PositiveQuery(link, "p") ?? 1, false);
        }
        return path is ["bangumi", "play", var ep] && ep.StartsWith("ep", StringComparison.Ordinal)
            && long.TryParse(ep.AsSpan(2), CultureInfo.InvariantCulture, out var episode) && episode > 0
            ? new(new(FormattableString.Invariant($"https://api.bilibili.com/pgc/view/web/season?ep_id={episode}")), episode, true) : null;
    }

    private static async Task<long?> ResolveBilibiliPageAsync(HttpClient client, BiliPage page, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(await client.GetByteArrayAsync(page.Request, ct).ConfigureAwait(false));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || ReadInt(root, "code") != 0)
        {
            return null;
        }
        JsonElement parts;
        if (page.IsEpisode)
        {
            if (!root.TryGetProperty("result", out var season) || season.ValueKind != JsonValueKind.Object
                || !season.TryGetProperty("episodes", out parts))
            {
                return null;
            }
        }
        else if (!root.TryGetProperty("data", out parts))
        {
            return null;
        }
        if (parts.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        var matches = parts.EnumerateArray().Where(part => part.ValueKind == JsonValueKind.Object
            && ReadInt(part, page.IsEpisode ? "id" : "page") == page.Id)
            .Select(part => ReadInt(part, "cid")).Where(value => value is > 0).Distinct().Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static async Task<byte[]> FetchCidAsync(HttpClient client, long cid, CancellationToken ct)
    {
        using var response = await client.GetAsync(
            FormattableString.Invariant($"https://comment.bilibili.com/{cid}.xml"), ct).ConfigureAwait(false);
        EnsureBilibiliResponse(response);
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    private async Task<byte[]> FetchCachedCidAsync(HttpClient client, long cid, CancellationToken ct)
    {
        if (!_automatic.TryGetValue(cid, out byte[]? bytes) || bytes is null)
        {
            bytes = await FetchCidAsync(client, cid, ct).ConfigureAwait(false);
            Cache(cid, bytes, TimeSpan.FromHours(2), bytes.Length);
        }
        return bytes;
    }

    private void Cache<T>(object key, T value, TimeSpan lifetime, int size = 0)
        => _automatic.Set(key, value, new MemoryCacheEntryOptions
        {
            Size = Math.Max(64 * 1024, size),
            AbsoluteExpirationRelativeToNow = lifetime,
        });

    private static async Task<byte[]?> FetchDanDanAsync(HttpClient client, DanDanCredentials credentials, NativePlaybackQueue queue,
        int episode, bool includeRelated, CancellationToken ct)
    {
        var query = FormattableString.Invariant($"api/v2/search/episodes?anime={Uri.EscapeDataString(queue.Title)}&episode={episode}");
        using var results = await ReadDanDanAsync(client, new(DanDanOrigin, query), credentials, allowRedirect: false, ct)
            .ConfigureAwait(false);
        var id = MatchDanDanEpisode(results.RootElement, queue.Title, queue.LookupAliases, episode);
        if (id is null)
        {
            return null;
        }
        var resource = FormattableString.Invariant($"api/v2/comment/{id}?withRelated={(includeRelated ? "true" : "false")}");
        using var comments = await ReadDanDanAsync(client, new(DanDanOrigin, resource), credentials, allowRedirect: true, ct)
            .ConfigureAwait(false);
        return CreateCommentDocument(comments.RootElement, ct);
    }

    internal static long? MatchDanDanEpisode(JsonElement result, string title, IReadOnlyList<string> aliases, int episode)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("animes", out var animes)
            || animes.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        var titles = aliases.Prepend(title).Select(Normalize).Where(value => value.Length > 0).ToHashSet(StringComparer.Ordinal);
        var matches = new HashSet<long>();
        foreach (var anime in animes.EnumerateArray())
        {
            if (anime.ValueKind != JsonValueKind.Object || !titles.Contains(Normalize(ReadString(anime, "animeTitle")))
                || !anime.TryGetProperty("episodes", out var episodes) || episodes.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            foreach (var candidate in episodes.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.Object))
            {
                var match = EpisodeNumber.Match(ReadString(candidate, "episodeTitle").Normalize(NormalizationForm.FormKC));
                if (match.Success && int.TryParse(match.Groups[1].Value, out var number) && number == episode
                    && candidate.TryGetProperty("episodeId", out var id) && id.ValueKind == JsonValueKind.Number
                    && id.TryGetInt64(out var value) && value > 0)
                {
                    matches.Add(value);
                }
            }
        }
        return matches.Count == 1 ? matches.Single() : null;
    }

    private static async Task<JsonDocument> ReadDanDanAsync(HttpClient client, Uri address, DanDanCredentials credentials,
        bool allowRedirect, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        var stamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var signature = Convert.ToBase64String(SHA256.HashData(
            Encoding.UTF8.GetBytes(credentials.AppId + stamp + address.AbsolutePath + credentials.AppSecret)));
        request.Headers.Add("X-AppId", credentials.AppId);
        request.Headers.Add("X-Timestamp", stamp);
        request.Headers.Add("X-Signature", signature);
        using var result = await client.SendAsync(request, ct).ConfigureAwait(false);
        if (allowRedirect && (int)result.StatusCode == 302 && result.Headers.Location is { } location
            && Uri.TryCreate(address, location, out var target) && target.Scheme == Uri.UriSchemeHttps
            && target.IsDefaultPort && string.IsNullOrEmpty(target.UserInfo)
            && (target.IdnHost.EndsWith(".dandanplay.net", StringComparison.Ordinal)
                || target.IdnHost.EndsWith(".dandanplay.com", StringComparison.Ordinal)))
        {
            // The redirected download uses its own URL. Keep authentication on the API origin.
            return JsonDocument.Parse(await client.GetByteArrayAsync(target, ct).ConfigureAwait(false));
        }
        result.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
    }

    internal static byte[]? CreateCommentDocument(JsonElement result, CancellationToken ct)
    {
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("comments", out var comments)
            || comments.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        using var output = new MemoryStream();
        var count = 0;
        using (var xml = XmlWriter.Create(output, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
        {
            xml.WriteStartElement("i");
            var seen = new HashSet<(string, string, string, string)>();
            foreach (var comment in comments.EnumerateArray().Take(30_000).Where(item => item.ValueKind == JsonValueKind.Object))
            {
                ct.ThrowIfCancellationRequested();
                var parameters = ReadString(comment, "p").Split(',', 4);
                var message = ReadString(comment, "m");
                if (parameters.Length < 3 || message.Length is 0 or > 180 || message.Any(char.IsControl)
                    || !message.All(ch => XmlConvert.IsXmlChar(ch) || char.IsSurrogate(ch))
                    || !seen.Add((parameters[0], parameters[1], parameters[2], message)))
                {
                    continue;
                }
                xml.WriteStartElement("d");
                xml.WriteAttributeString("p", $"{parameters[0]},{parameters[1]},25,{parameters[2]}");
                xml.WriteString(message);
                xml.WriteEndElement();
                if (++count % 100 == 0)
                {
                    xml.Flush();
                    if (output.Length >= DanmakuTrack.MaxDocumentSize - 128_000)
                    {
                        break;
                    }
                }
            }
            xml.WriteEndElement();
        }
        return count == 0 ? null : output.ToArray();
    }

    private static string ReadString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static long? ReadInt(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number : null;

    private static string Normalize(string title)
        => string.Concat(title.Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit)).ToUpperInvariant();

    private static Stream AsStream(byte[] data) => new MemoryStream(data, writable: false);

    public void Dispose()
    {
        _automatic.Dispose();
        _lookupGate.Dispose();
    }
}
