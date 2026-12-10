using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using AniVault.Metadata;
using static AniVault.Playback.PlaybackCatalog;

namespace AniVault.Playback;

internal sealed class XifanPlayback(IHttpClientFactory clients)
{
    private readonly SemaphoreSlim _ticketGate = new(1);
    private readonly Dictionary<Uri, (DateTimeOffset NextRequest, bool RateLimited)> _ticketWindows = [];
    private readonly SharedProviderOperation<(string Api, Uri? Website, int Episode, bool Manual), JsonElement> _tickets = new();
    // The provider publishes this anonymous client key in its public frontend configuration.
    private const string PublishableKey = "sb_publishable_OBIVAWACIX6lPXrO98_z24_HcsmalkA";

    public static async Task<PlaybackResult> SearchAsync(HttpClient client, PlaybackSource source, string title,
        IReadOnlyList<string> knownAliases, Func<PlaybackPlaylist, CancellationToken, Task<IReadOnlyList<PlaybackEpisode>>> loadDetails,
        CancellationToken ct, int? requiredEpisode)
    {
        var matches = new List<PlaybackPlaylist>();
        foreach (var term in PlaybackTitleSearch.Terms(title, knownAliases, PlaybackTitleSearch.ChineseKeyword(title)))
        {
            matches.AddRange(await SearchTitlesAsync(client, source, term, ct));
            if (PlaybackTitleSearch.RankMatches(title, knownAliases, matches).Any())
            {
                break;
            }
        }
        return await LoadExactMatchAsync(source, title, knownAliases, matches.DistinctBy(match => match.Id).ToArray(),
            loadDetails, ct, requiredEpisode);
    }

    private static async Task<PlaybackPlaylist[]> SearchTitlesAsync(HttpClient client, PlaybackSource source, string title, CancellationToken ct)
    {
        using var response = await PostAsync(client, source, "rest/v1/rpc/search_animes", new
        {
            search_term = title,
            page_number = 1,
            items_per_page = 12,
            sort_by = "bangumi_score",
            sort_order = "desc",
            filter_only_published = true,
        }, ct);
        if (response.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Expected Xifan search results.");
        }

        return response.RootElement.EnumerateArray()
            .Where(row => PositiveNumber(row, "id") is not null && StringProperty(row, "title") is { Length: > 0 })
            .Select(row => new PlaybackPlaylist(PositiveNumber(row, "id")!.Value.ToString(CultureInfo.InvariantCulture),
                StringProperty(row, "title")!))
            .DistinctBy(row => row.Id).Take(12).ToArray();
    }

    public static async Task<IReadOnlyList<PlaybackEpisode>> GetEpisodesAsync(HttpClient client, PlaybackSource provider, string id, CancellationToken ct)
    {
        if (!int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var subjectId) || subjectId <= 0)
        {
            return [];
        }

        using var response = await PostAsync(client, provider, "rest/v1/rpc/get_anime_detail", new { p_id = subjectId }, ct);
        var episodes = new SortedDictionary<int, (string Title, List<PlaybackStream> Lines)>();
        foreach (var source in ArrayItems(response.RootElement, "sources").Take(12))
        {
            if (StringProperty(source, "name") is not { Length: > 0 and <= 100 } lineName)
            {
                continue;
            }

            foreach (var item in ArrayItems(source, "episodes").Take(150))
            {
                if (StringProperty(item, "kind") is not ("main" or "movie")
                    || PositiveNumber(item, "id") is not { } episodeId
                    || PositiveNumber(item, "episode_number") is not { } number)
                {
                    continue;
                }

                if (!episodes.TryGetValue(number, out var episode))
                {
                    episode = (StringProperty(item, "title") ?? number.ToString(CultureInfo.InvariantCulture), []);
                    episodes.Add(number, episode);
                }

                var page = new Uri(provider.WebsiteOrigin!, FormattableString.Invariant($"anime/{subjectId}/play/{episodeId}"));
                episode.Lines.Add(new PlaybackStream(page, lineName, PlaybackProvider.Xifan, episodeId));
            }
        }

        return episodes.Take(150).Select(pair => new PlaybackEpisode(pair.Value.Title, pair.Value.Lines[0].Url,
            pair.Key, pair.Value.Lines.Distinct().ToArray())).ToArray();
    }

    public async Task<Uri?> ResolveAsync(PlaybackSource source, PlaybackStream stream, bool allowBrowserRetry, CancellationToken ct)
    {
        if (stream.ProviderEpisodeId is not > 0)
        {
            return null;
        }

        var id = stream.ProviderEpisodeId.Value;
        var response = await _tickets.RunAsync((source.ApiOrigin!, source.WebsiteOrigin, id, allowBrowserRetry), async token =>
        {
            using var client = clients.CreateClient(ClientName);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(9));
            using var ticket = await RequestTicketAsync(client, source, id, deadline.Token).ConfigureAwait(false);
            return ticket.RootElement.Clone();
        }, ct).ConfigureAwait(false);
        foreach (var candidate in ArrayItems(response, "candidates"))
        {
            if (StringProperty(candidate, "source_name") == stream.Name
                && TryHttpsUrl(StringProperty(candidate, "url")) is { } address
                && IsDirectMedia(address))
            {
                return address;
            }
        }

        return null;
    }

    private async Task<JsonDocument> RequestTicketAsync(HttpClient client, PlaybackSource source, int episodeId, CancellationToken ct)
    {
        var origin = new Uri(source.ApiOrigin!);
        await _ticketGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_ticketWindows.TryGetValue(origin, out var window))
            {
                var wait = window.NextRequest - DateTimeOffset.UtcNow;
                if (wait > TimeSpan.Zero)
                {
                    if (window.RateLimited)
                    {
                        throw new PlaybackRateLimitedException(window.NextRequest);
                    }
                    await Task.Delay(wait, ct).ConfigureAwait(false);
                }
            }
            _ticketWindows[origin] = (DateTimeOffset.UtcNow.AddSeconds(1), false);

            using var request = CreateRequest(source, "functions/v1/issue-web-playback",
                new { action = "fallback", episode_id = episodeId });
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var now = DateTimeOffset.UtcNow;
                var header = response.Headers.RetryAfter;
                var retryAt = header?.Date
                    ?? now.AddSeconds(Math.Clamp(header?.Delta?.TotalSeconds ?? 30, 1, (DateTimeOffset.MaxValue - now).TotalSeconds - 1));
                if (retryAt <= now)
                {
                    retryAt = now.AddSeconds(1);
                }
                _ticketWindows[origin] = (retryAt, true);
                throw new PlaybackRateLimitedException(retryAt);
            }
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(1024 * 1024, ct).ConfigureAwait(false);
            await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(body, cancellationToken: ct).ConfigureAwait(false);
        }
        finally
        {
            _ticketGate.Release();
        }
    }

    private static async Task<JsonDocument> PostAsync(HttpClient client, PlaybackSource source, string path, object body, CancellationToken ct)
    {
        using var request = CreateRequest(source, path, body);
        return await ReadJsonAsync(client, request, ct);
    }

    private static HttpRequestMessage CreateRequest(PlaybackSource source, string path, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(source.ApiOrigin!), path))
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("apikey", PublishableKey);
        request.Headers.Authorization = new("Bearer", PublishableKey);
        request.Headers.Add("Origin", source.WebsiteOrigin!.GetLeftPart(UriPartial.Authority));
        return request;
    }
}

internal sealed class PlaybackRateLimitedException(DateTimeOffset retryAt)
    : ProviderAccessException(HttpStatusCode.TooManyRequests, retryAt);
