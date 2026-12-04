using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AniVault.Metadata.Providers;
using Microsoft.Extensions.Logging;

namespace AniVault.Metadata;

/// <summary>
/// Downloads a remote image to a temporary file. Only ever called for a URL the user
/// explicitly chose to download (poster / backdrop import). Enforces a size cap and a
/// basic content-type check so a bad URL cannot flood the disk.
/// </summary>
public interface IImageDownloadService
{
    /// <summary>Downloads <paramref name="url"/> to a temp file and returns its path, or null on failure.</summary>
    Task<string?> DownloadToTempAsync(string url, CancellationToken cancellationToken = default);
}

public sealed class ImageDownloadService : IImageDownloadService
{
    private const long MaxBytes = 15 * 1024 * 1024;

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<ImageDownloadService> _logger;

    public ImageDownloadService(IHttpClientFactory httpClientFactory, ILogger<ImageDownloadService> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public async Task<string?> DownloadToTempAsync(string url, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        var token = deadline.Token;
        string? temporary = null;
        var complete = false;
        try
        {
            using var client = _httpClientFactory.CreateClient(ProviderHttp.HttpClientName);
            using var request = ProviderRequestPolicy.Begin($"artwork:{uri.Authority}", ProviderStage.Media, allowBrowserRetry: true);
            using var response = await OpenArtworkAsync(client, uri, token).ConfigureAwait(false);
            if (response is null || !response.IsSuccessStatusCode)
            {
                return null;
            }

            var mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (!mediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (response.Content.Headers.ContentLength is > MaxBytes)
            {
                return null;
            }

            var extension = mediaType.ToLowerInvariant() switch
            {
                "image/png" => ".png",
                "image/webp" => ".webp",
                "image/bmp" => ".bmp",
                _ => ".jpg",
            };

            temporary = Path.Combine(Path.GetTempPath(), $"anivault-dl-{Guid.NewGuid():N}{extension}");

            await using var source = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            await using var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);

            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > MaxBytes)
                {
                    return null;
                }

                await target.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            }

            await target.FlushAsync(token).ConfigureAwait(false);
            complete = true;
            return temporary;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            complete = false;
            _logger.LogWarning("Artwork download from {Host} failed with {Failure}.", uri.IdnHost, ex.GetType().Name);
            return null;
        }
        finally
        {
            if (!complete && temporary is not null)
            {
                try { File.Delete(temporary); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.LogDebug("Artwork temporary file cleanup failed with {Failure}.", ex.GetType().Name);
                }
            }
        }
    }

    private static async Task<HttpResponseMessage?> OpenArtworkAsync(HttpClient client, Uri uri, CancellationToken ct)
    {
        for (var hop = 0; hop < 4; hop++)
        {
            var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if ((int)response.StatusCode is < 300 or >= 400)
            {
                return response;
            }
            using (response)
            {
                if (response.Headers.Location is not { } location || !Uri.TryCreate(uri, location, out var next)
                    || next.Scheme != Uri.UriSchemeHttps || next.UserInfo.Length != 0)
                {
                    return null;
                }
                uri = next;
            }
        }
        return null;
    }
}
