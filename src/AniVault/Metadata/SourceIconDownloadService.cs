using System.IO;
using System.Net.Http;
using AniVault.Metadata.Providers;
using AniVault.Models;
using AniVault.Services;

namespace AniVault.Metadata;

internal sealed record PlaybackSourceReference(string IconUrl, string? BrowserSearch = null)
{
    internal static PlaybackSourceReference? For(string? sourceId) => sourceId switch
    {
        "Playback.Girigiri" => new("https://ani.girigirilove.com/brand/icon.png"),
        "Playback.Xifan" => new("https://next.xifanacg.com/favicon.ico"),
        "Playback.Qisefan" => new("https://www.7sefun.top//pc/img/favicon.ico"),
        "Playback.Age" => new("https://cdn.aqdstatic.com:966/large/008bLEJGgy1hc40ennm4uj306o06omx9.jpg",
            "https://www.agedm.io/search?query={title}"),
        "Playback.Moonci" => new("https://www.moonci.com/template/conch/asset/img/favicon.png",
            "https://www.moonci.com/search/-------------.html?wd={title}"),
        "Playback.AkiAnime" => new("https://www.akianime.cc/template/dsn2/static/img/icon.png",
            "https://www.akianime.cc/bgmsearch/-------------.html?wd={title}"),
        "Playback.OrangeAnime" => new("https://r2img.nanoacg.com/favicon.png",
            "https://www.mgnacg.com/search/-------------/?wd={title}"),
        _ => null,
    };
}

public interface ISourceIconDownloadService
{
    Task<byte[]?> DownloadAsync(string sourceId, CancellationToken ct);
}

internal sealed class SourceIconDownloadService(IHttpClientFactory clients, ISettingsService settings) : ISourceIconDownloadService
{
    private const int MaxBytes = 512 * 1024;

    public async Task<byte[]?> DownloadAsync(string sourceId, CancellationToken ct)
    {
        if (PlaybackSourceReference.For(sourceId) is not { } reference
            || !await settings.GetBoolAsync(SettingKeys.OnlineSearchEnabled, SettingKeys.DefaultOnlineSearchEnabled, ct).ConfigureAwait(false))
        {
            return null;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        var token = deadline.Token;
        var uri = new Uri(reference.IconUrl);
        using var client = clients.CreateClient(ProviderHttp.HttpClientName);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.ParseAdd("image/*");
        using var operation = ProviderRequestPolicy.Begin($"source-icon:{uri.Authority}", ProviderStage.Metadata, allowBrowserRetry: true);
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is 0 or > MaxBytes
                || response.Content.Headers.ContentType?.MediaType is not { } mediaType
                || !mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            await response.Content.LoadIntoBufferAsync(MaxBytes, token).ConfigureAwait(false);
            return await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return null;
        }
    }
}
