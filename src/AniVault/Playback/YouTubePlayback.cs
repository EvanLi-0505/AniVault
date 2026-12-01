using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static AniVault.Playback.PlaybackCatalog;

namespace AniVault.Playback;

internal static partial class YouTubePlayback
{
    private const string Api = "https://www.googleapis.com/youtube/v3/";

    public static async Task<PlaybackResult> SearchAsync(
        HttpClient client, PlaybackSource source, string title, string key, CancellationToken ct)
    {
        using var search = await GetJsonAsync(client,
            $"search?part=snippet&type=playlist&maxResults=5&channelId={source.ChannelId}&q={Uri.EscapeDataString(title)}",
            key, ct);
        var playlists = Items(search)
            .Where(item => ObjectProperty(item, "snippet") is { } snippet
                && StringProperty(snippet, "channelId") == source.ChannelId)
            .Select(item => (Id: StringProperty(ObjectProperty(item, "id") ?? default, "playlistId"),
                Title: WebUtility.HtmlDecode(StringProperty(ObjectProperty(item, "snippet") ?? default, "title"))))
            .Where(p => IsYouTubeId(p.Id) && !string.IsNullOrWhiteSpace(p.Title))
            .Select(p => new PlaybackPlaylist(p.Id!, p.Title!))
            .DistinctBy(p => p.Id)
            .ToArray();

        // Do not guess between seasons, dubs or compilations when the name is ambiguous.
        var normalizedTitle = Normalize(title);
        var exact = playlists.Where(p => Normalize(PlaylistSuffix().Replace(p.Title, string.Empty)) == normalizedTitle)
            .Take(2).ToArray();
        IReadOnlyList<PlaybackEpisode> episodes = [];
        if (exact.Length == 1)
        {
            try
            {
                episodes = await GetEpisodesAsync(client, exact[0].Id, key, ct);
            }
            catch (Exception ex) when ((ex is HttpRequestException or JsonException or OperationCanceledException)
                                       && !ct.IsCancellationRequested)
            {
                return new PlaybackResult(source, [], playlists, Failed: true);
            }
        }

        return new PlaybackResult(source, episodes, playlists, LoadedPlaylist: exact.Length == 1 ? exact[0] : null);
    }

    public static async Task<IReadOnlyList<PlaybackEpisode>> GetEpisodesAsync(
        HttpClient client, string playlistId, string key, CancellationToken ct)
    {
        if (!IsYouTubeId(playlistId))
        {
            return [];
        }

        var videos = new List<PlaybackEpisode>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? next = null;
        for (var page = 0; page < 3; page++)
        {
            var suffix = next is null ? string.Empty : $"&pageToken={Uri.EscapeDataString(next)}";
            using var result = await GetJsonAsync(
                client, $"playlistItems?part=snippet&maxResults=50&playlistId={playlistId}{suffix}", key, ct);
            foreach (var item in Items(result))
            {
                if (ObjectProperty(item, "snippet") is not { } snippet
                    || StringProperty(ObjectProperty(snippet, "resourceId") ?? default, "videoId") is not { Length: 11 } id
                    || !IsYouTubeId(id)
                    || StringProperty(snippet, "title") is not { Length: > 0 } title
                    || title is "Private video" or "Deleted video"
                    || !seen.Add(id))
                {
                    continue;
                }

                videos.Add(new PlaybackEpisode(WebUtility.HtmlDecode(title), new Uri($"https://www.youtube.com/watch?v={id}")));
            }

            next = StringProperty(result.RootElement, "nextPageToken");
            if (string.IsNullOrEmpty(next))
            {
                break;
            }
        }

        return videos;
    }

    private static bool IsYouTubeId(string? value)
        => value is { Length: > 0 and <= 100 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    private static string Normalize(string value)
        => string.Concat(value.Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit)).ToUpperInvariant();

    [GeneratedRegex(@"\s*[\[【(](?:ENG(?:LISH)? SUB|CHINESE SUB|ANI-ONE ASIA|MUSE ASIA)[\]】)]\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlaylistSuffix();

    private static JsonElement? ObjectProperty(JsonElement element, string key)
        => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var field)
            && field.ValueKind == JsonValueKind.Object ? field : null;

    private static JsonElement.ArrayEnumerator Items(JsonDocument document)
    {
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Missing YouTube items.");
        }

        return items.EnumerateArray();
    }

    private static async Task<JsonDocument> GetJsonAsync(HttpClient client, string path, string key, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Api + path);
        request.Headers.Add("x-goog-api-key", key);
        return await ReadJsonAsync(client, request, ct);
    }
}
