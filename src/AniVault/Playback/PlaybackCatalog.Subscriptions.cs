using System.IO;
using System.Net.Http;
using System.Text.Json;

namespace AniVault.Playback;

public sealed partial class PlaybackCatalog
{
    public async Task<IReadOnlyList<CustomPlaybackSource>> LoadSubscriptionAsync(string catalogId, CancellationToken ct)
    {
        if (catalogId is not ("css1" or "bt1") || !await IsEnabledAsync().ConfigureAwait(false))
        {
            return [];
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var token = deadline.Token;
        using var client = clients.CreateClient(ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://sub.creamycake.org/v1/{catalogId}.json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(512 * 1024, token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        return ReadSubscription(document.RootElement, catalogId);
    }

    internal static IReadOnlyList<CustomPlaybackSource> ReadSubscription(JsonElement root, string catalogId)
    {
        if (PositiveNumber(root, "schemaVersion") != 2)
        {
            throw new InvalidDataException("Unsupported playback subscription version.");
        }

        var existingNames = BuiltInSources.Select(source => source.WebsiteOrigin?.Host)
            .OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var supportedFactory = catalogId == "bt1" ? "rss" : "web-selector";
        var sources = new List<CustomPlaybackSource>();
        foreach (var row in ArrayItems(root, "mediaSources").Take(100))
        {
            if (StringProperty(row, "factoryId") != supportedFactory || StringProperty(row, "id") is "dida-yingshi" or "2k-dongman"
                || !row.TryGetProperty("arguments", out var arguments) || arguments.ValueKind != JsonValueKind.Object
                || !arguments.TryGetProperty("searchConfig", out var search)
                || StringProperty(arguments, "name") is not { } name
                || StringProperty(search, "searchUrl") is not { } searchUrl
                || !searchUrl.Contains("{keyword}", StringComparison.Ordinal))
            {
                continue;
            }

            var source = new CustomPlaybackSource(name, searchUrl.Replace("{keyword}", "{title}", StringComparison.Ordinal),
                BrowserOnly: true);
            if (IsValidSource(source) && TryHttpsUrl(source.UrlTemplate) is { HostNameType: UriHostNameType.Dns, IsLoopback: false } uri
                && !existingNames.Contains(uri.Host))
            {
                sources.Add(source);
            }
        }
        return sources.DistinctBy(source => source.UrlTemplate).ToArray();
    }
}
