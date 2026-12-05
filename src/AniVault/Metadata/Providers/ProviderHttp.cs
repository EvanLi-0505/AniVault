using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AniVault.Metadata.Providers;

/// <summary>
/// Shared HTTP plumbing for metadata providers: one configured <see cref="HttpClient"/>,
/// JSON parsing, and translation of network / status failures into a single
/// <see cref="MetadataProviderException"/> with a user-friendly message.
/// </summary>
internal sealed class ProviderHttp
{
    public const string HttpClientName = "metadata";
    private const int MaxJsonBytes = 2 * 1024 * 1024;

    private readonly HttpClient _client;
    private readonly string _providerName;
    private readonly int _maxJsonBytes;

    public ProviderHttp(IHttpClientFactory httpClientFactory, string providerName, int maxJsonBytes = MaxJsonBytes)
    {
        _client = httpClientFactory.CreateClient(HttpClientName);
        _providerName = providerName;
        _maxJsonBytes = maxJsonBytes;
    }

    public Task<JsonDocument> GetJsonAsync(string url, CancellationToken cancellationToken)
        => SendAsync(new HttpRequestMessage(HttpMethod.Get, url), cancellationToken);

    public Task<JsonDocument> PostJsonAsync(string url, object body, CancellationToken cancellationToken)
        => SendAsync(new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) }, cancellationToken);

    public HttpRequestMessage NewRequest(HttpMethod method, string url) => new(method, url);

    public async Task<JsonDocument> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var ownedRequest = request;
        if (request.RequestUri is not { IsAbsoluteUri: true, Scheme: "https", UserInfo.Length: 0 })
        {
            throw new MetadataProviderException($"{_providerName} requires an HTTPS address.");
        }
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_client.Timeout == Timeout.InfiniteTimeSpan ? TimeSpan.FromSeconds(20) : _client.Timeout);
        var token = deadline.Token;
        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException("Metadata request failed.", null, response.StatusCode);
            }
            await response.Content.LoadIntoBufferAsync(_maxJsonBytes, token).ConfigureAwait(false);
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            return await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MetadataProviderException($"{_providerName} did not respond in time. Check your connection and try again.");
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var retry = ex is ProviderAccessException pause ? $" Retry after {pause.RetryAt.LocalDateTime:t}." : string.Empty;
            throw new MetadataProviderException($"{_providerName} is rate-limiting requests.{retry}", ex);
        }
        catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new MetadataProviderException($"{_providerName} refused access. Check the provider or its API key.", ex);
        }
        catch (HttpRequestException ex)
        {
            var detail = ex.StatusCode is { } status ? $" (HTTP {(int)status})" : string.Empty;
            throw new MetadataProviderException($"{_providerName} could not complete the request{detail}.", ex);
        }
        catch (JsonException ex)
        {
            throw new MetadataProviderException($"{_providerName} returned a response AniVault could not understand.", ex);
        }
    }
}
