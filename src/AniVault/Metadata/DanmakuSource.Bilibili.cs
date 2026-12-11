using System.Net;
using System.Net.Http;
using System.Text.Json;
using AniVault.Playback;
using Microsoft.Extensions.Caching.Memory;

namespace AniVault.Metadata;

internal sealed partial class DanmakuSource
{
    private static readonly TimeSpan BilibiliMissLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan BilibiliBlockLifetime = TimeSpan.FromMinutes(30);
    private DateTimeOffset _bilibiliPausedUntil;

    // Called under the existing automatic lookup gate, including the cache and settings reads.
    private async Task<byte[]?> FetchMatchedBilibiliAsync(HttpClient client, NativePlaybackQueue queue,
        int episode, CancellationToken ct)
    {
        var titleKey = (queue.Title, Aliases: string.Join('\n', queue.LookupAliases));
        if (!_automatic.TryGetValue(titleKey, out long? mediaId))
        {
            mediaId = BilibiliDanmakuCatalog.FindMediaId(queue.Title, queue.LookupAliases);
            Cache(titleKey, mediaId, TimeSpan.FromHours(2));
        }
        if (mediaId is not { } media)
        {
            return null;
        }

        var key = FormattableString.Invariant($"playback.danmaku.bilibili.{media}.{episode}");
        long? cid = long.TryParse(await settings.GetAsync(key, ct).ConfigureAwait(false), out var saved) && saved > 0 ? saved : null;
        if (cid is { } cached && _automatic.TryGetValue(cached, out byte[]? data))
        {
            return data;
        }
        if (_bilibiliPausedUntil > DateTimeOffset.UtcNow)
        {
            return null;
        }

        try
        {
            if (cid is null)
            {
                var seasonKey = ("bilibili-season", media);
                if (!_automatic.TryGetValue(seasonKey, out Dictionary<int, long>? episodes))
                {
                    try
                    {
                        episodes = await FetchBilibiliSeasonAsync(client, media, ct).ConfigureAwait(false);
                        Cache(seasonKey, episodes, episodes is { Count: > 0 } ? TimeSpan.FromHours(2) : BilibiliMissLifetime);
                    }
                    catch (Exception ex) when (IsBilibiliFailure(ex, ct))
                    {
                        Cache<Dictionary<int, long>?>(seasonKey, null, BilibiliMissLifetime);
                        throw;
                    }
                }
                if (episodes is null || !episodes.TryGetValue(episode, out var resolved))
                {
                    return null;
                }
                cid = resolved;
                ct.ThrowIfCancellationRequested();
                await settings.SetAsync(key, FormattableString.Invariant($"{resolved}"), ct).ConfigureAwait(false);
            }

            var failureKey = ("bilibili-xml-miss", cid.Value);
            if (_automatic.TryGetValue(failureKey, out _))
            {
                return null;
            }
            try
            {
                return await FetchCachedCidAsync(client, cid.Value, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsBilibiliFailure(ex, ct))
            {
                Cache(failureKey, true, BilibiliMissLifetime);
                throw;
            }
        }
        catch (Exception ex) when (IsBilibiliFailure(ex, ct))
        {
            if (ex is HttpRequestException { StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.PreconditionFailed or HttpStatusCode.TooManyRequests })
            {
                _bilibiliPausedUntil = DateTimeOffset.UtcNow + BilibiliBlockLifetime;
                if (ex is ProviderAccessException access && access.RetryAt > _bilibiliPausedUntil)
                {
                    _bilibiliPausedUntil = access.RetryAt;
                }
            }
            return null;
        }
    }

    private static bool IsBilibiliFailure(Exception ex, CancellationToken ct)
        => !ct.IsCancellationRequested && ex is HttpRequestException or JsonException or OperationCanceledException;

    private static async Task<Dictionary<int, long>?> FetchBilibiliSeasonAsync(HttpClient client, long mediaId, CancellationToken ct)
    {
        using var media = await GetBilibiliMetadataAsync(client, "media", "media_id", mediaId, ct).ConfigureAwait(false);
        if (BilibiliResult(media.RootElement) is not { } match || ReadInt(match, "media_id") != mediaId
            || ReadInt(match, "season_id") is not (> 0 and var seasonId))
        {
            return null;
        }

        using var season = await GetBilibiliMetadataAsync(client, "season", "season_id", seasonId, ct).ConfigureAwait(false);
        return BilibiliResult(season.RootElement) is { } result && ReadInt(result, "season_id") == seasonId
            && ReadInt(result, "media_id") == mediaId ? BilibiliDanmakuCatalog.ReadEpisodes(result) : null;
    }

    private static async Task<JsonDocument> GetBilibiliMetadataAsync(HttpClient client, string resource, string parameter,
        long id, CancellationToken ct)
    {
        using var response = await client.GetAsync(
            FormattableString.Invariant($"https://api.bilibili.com/pgc/view/web/{resource}?{parameter}={id}"), ct).ConfigureAwait(false);
        EnsureBilibiliResponse(response);
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
    }

    private static void EnsureBilibiliResponse(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.PreconditionFailed or HttpStatusCode.TooManyRequests
            || response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "text/html")
        {
            var retry = response.Headers.RetryAfter;
            var until = retry?.Date ?? DateTimeOffset.UtcNow + (retry?.Delta ?? BilibiliBlockLifetime);
            throw new ProviderAccessException(response.IsSuccessStatusCode ? HttpStatusCode.PreconditionFailed : response.StatusCode, until);
        }
        response.EnsureSuccessStatusCode();
    }

    private static JsonElement? BilibiliResult(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        var code = ReadInt(root, "code");
        if (code is -412 or -352 or -429)
        {
            throw new ProviderAccessException(HttpStatusCode.PreconditionFailed, DateTimeOffset.UtcNow + BilibiliBlockLifetime);
        }
        return code == 0 && root.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Object ? result : null;
    }
}
