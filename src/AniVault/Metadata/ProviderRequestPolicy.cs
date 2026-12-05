using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using Microsoft.Extensions.Logging;

namespace AniVault.Metadata;

internal enum ProviderStage { Search, Episodes, StreamAddress, QualityProbe, Metadata, Media }

internal class ProviderAccessException(HttpStatusCode status, DateTimeOffset retryAt)
    : HttpRequestException(status == HttpStatusCode.TooManyRequests ? "Provider rate limit." : "Provider requires browser access.", null, status)
{
    public DateTimeOffset RetryAt { get; } = retryAt;
}

internal sealed class ProviderRequestPolicy(TimeProvider? timeProvider = null)
{
    private sealed class SourceState
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public ProviderAccessException? Blocked;
        public DateTimeOffset NextRequest;
    }

    private readonly ConcurrentDictionary<(string Source, bool Media), SourceState> _sources = new();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private static readonly AsyncLocal<Operation?> Current = new();

    private sealed record Operation(string Source, ProviderStage Stage, bool AllowBrowserRetry) : IDisposable
    {
        private readonly Operation? _previous = Current.Value;
        public void Dispose() => Current.Value = _previous;
    }

    internal static IDisposable Begin(string source, ProviderStage stage, bool allowBrowserRetry = false)
    {
        var operation = new Operation(source, stage, allowBrowserRetry);
        Current.Value = operation;
        return operation;
    }

    internal static IDisposable? AtStage(ProviderStage stage)
        => Current.Value is { } operation ? Begin(operation.Source, stage, operation.AllowBrowserRetry) : null;

    internal async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, bool media,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, ILogger logger, CancellationToken ct)
    {
        var operation = Current.Value;
        var host = request.RequestUri!.IdnHost;
        var stage = media ? ProviderStage.Media : operation?.Stage ?? ProviderStage.Metadata;
        var source = media ? host : operation?.Source ?? host;
        var state = _sources.GetOrAdd((source, media), static _ => new());
        var started = Stopwatch.GetTimestamp();
        var sent = false;
        await state.Gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = _time.GetUtcNow();
            if (state.Blocked is { } previous)
            {
                if (previous.RetryAt > now || previous.StatusCode == HttpStatusCode.Forbidden && !media && operation?.AllowBrowserRetry != true)
                {
                    throw new ProviderAccessException(previous.StatusCode!.Value, previous.RetryAt);
                }
                if (previous.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    state.Blocked = null;
                }
            }

            if (!media)
            {
                var delay = state.NextRequest - now;
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, ct).ConfigureAwait(false);
                }
                state.NextRequest = _time.GetUtcNow().AddMilliseconds(250);
            }
            sent = true;
            var response = await send(request, ct).ConfigureAwait(false);
            var blocked = response.StatusCode == HttpStatusCode.Forbidden
                || response.Headers.TryGetValues("cf-mitigated", out var headers)
                   && headers.Any(value => value.Equals("challenge", StringComparison.OrdinalIgnoreCase));
            if (response.StatusCode == HttpStatusCode.TooManyRequests || blocked)
            {
                now = _time.GetUtcNow();
                var status = blocked && response.StatusCode != HttpStatusCode.TooManyRequests
                    ? HttpStatusCode.Forbidden : HttpStatusCode.TooManyRequests;
                var retry = response.Headers.RetryAfter;
                var seconds = retry?.Delta?.TotalSeconds ?? (status == HttpStatusCode.Forbidden ? 5 : 60);
                var until = retry?.Date ?? now.AddSeconds(Math.Clamp(seconds, 1, (DateTimeOffset.MaxValue - now).TotalSeconds - 1));
                if (until <= now)
                {
                    until = now.AddSeconds(1);
                }
                state.Blocked = new ProviderAccessException(status, until);
                response.Dispose();
                throw new ProviderAccessException(status, until);
            }
            if (response.IsSuccessStatusCode)
            {
                state.Blocked = null;
            }

            if (!media)
            {
                logger.LogInformation("Provider HTTP {Stage} {Host} returned {Status} in {ElapsedMs:F0} ms.",
                    stage, host, (int)response.StatusCode, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            return response;
        }
        catch (ProviderAccessException ex)
        {
            if (sent)
            {
                logger.LogWarning("Provider HTTP {Stage} {Host} returned {Status}. Paused until {RetryAt} after {ElapsedMs:F0} ms.",
                    stage, host, (int)ex.StatusCode!, ex.RetryAt, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            else
            {
                logger.LogInformation("Provider HTTP {Stage} {Host} skipped locally due to {Status}. Paused until {RetryAt}.",
                    stage, host, (int)ex.StatusCode!, ex.RetryAt);
            }
            throw;
        }
        catch (Exception ex) when (!media && ex is HttpRequestException or OperationCanceledException)
        {
            logger.LogInformation("Provider HTTP {Stage} {Host} ended with {Failure} after {ElapsedMs:F0} ms.",
                stage, host, ex.GetType().Name, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            throw;
        }
        finally
        {
            state.Gate.Release();
        }
    }
}

internal sealed class ProviderRequestHandler(ProviderRequestPolicy policy, ILogger<ProviderRequestHandler> logger, bool media)
    : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => policy.SendAsync(request, media, base.SendAsync, logger, cancellationToken);
}
