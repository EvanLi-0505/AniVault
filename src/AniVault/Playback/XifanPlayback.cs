using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using static AniVault.Playback.PlaybackCatalog;

namespace AniVault.Playback;

internal static class XifanPlayback
{
    // The provider publishes this anonymous client key in its public frontend configuration.
    private const string PublishableKey = "sb_publishable_OBIVAWACIX6lPXrO98_z24_HcsmalkA";

    public static async Task<PlaybackResult> SearchAsync(HttpClient client, PlaybackSource source, string title,
        IReadOnlyList<string> knownAliases, CancellationToken ct)
    {
        var matches = new List<PlaybackPlaylist>();
        var terms = knownAliases.Prepend(title).Where(term => term.Length is > 0 and <= 250)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(4);
        foreach (var term in terms)
        {
            matches.AddRange(await SearchTitlesAsync(client, source, term, ct));
            if (ExactMatches(title, knownAliases, matches.DistinctBy(match => match.Id)).Length > 0)
            {
                break;
            }
        }
        return await LoadExactMatchAsync(source, title, knownAliases, matches.DistinctBy(match => match.Id).ToArray(),
            (id, token) => GetEpisodesAsync(client, source, id, token), ct);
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

    public static async Task<Uri?> ResolveAsync(HttpClient client, PlaybackSource source, PlaybackStream stream, CancellationToken ct)
    {
        if (stream.ProviderEpisodeId is not > 0)
        {
            return null;
        }

        using var response = await PostAsync(client, source, "functions/v1/issue-web-playback",
            new { action = "fallback", episode_id = stream.ProviderEpisodeId.Value }, ct);
        foreach (var candidate in ArrayItems(response.RootElement, "candidates"))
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

    private static async Task<JsonDocument> PostAsync(HttpClient client, PlaybackSource source, string path, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(source.ApiOrigin!), path))
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("apikey", PublishableKey);
        request.Headers.Authorization = new("Bearer", PublishableKey);
        request.Headers.Add("Origin", source.WebsiteOrigin!.GetLeftPart(UriPartial.Authority));
        return await ReadJsonAsync(client, request, ct);
    }
}
