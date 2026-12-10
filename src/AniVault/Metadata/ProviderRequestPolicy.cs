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
    private const int MaxPlaybackHtmlBytes = 2 * 1024 * 1024;
    private sealed class SourceState
    {
        public readonly SemaphoreSlim Gate = new(1, 1);
        public ProviderAccessException? Blocked;
        public DateTimeOffset NextRequest;
        public DateTimeOffset NextSearch;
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

    internal async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, bool media,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, ILogger logger, CancellationToken ct)
    {
        var operation = Current.Value;
        var host = request.RequestUri!.IdnHost;
        var stage = media ? ProviderStage.Media : operation?.Stage ?? ProviderStage.Metadata;
        var source = media ? host : operation?.Source ?? host;
        var playback = !media && source.StartsWith("playback:", StringComparison.Ordinal);
        var girigiri = source.StartsWith("playback:Girigiri:", StringComparison.Ordinal);
        var limitedSource = girigiri || source.StartsWith("playback:Xifan:", StringComparison.Ordinal);
        var state = _sources.GetOrAdd((source, media), static _ => new());
        var started = Stopwatch.GetTimestamp();
        var sent = false;
        var gateHeld = false;
        DateTimeOffset now;
        try
        {
            while (true)
            {
                await state.Gate.WaitAsync(ct).ConfigureAwait(false);
                gateHeld = true;
                now = _time.GetUtcNow();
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

                if (media)
                {
                    break;
                }
                var searchInterval = girigiri && stage == ProviderStage.Search;
                var next = searchInterval && state.NextSearch > state.NextRequest ? state.NextSearch : state.NextRequest;
                var delay = next - now;
                if (delay > TimeSpan.Zero)
                {
                    // Waiting for another title search must leave the gate free for episode/playback requests.
                    state.Gate.Release();
                    gateHeld = false;
                    await Task.Delay(delay, _time, ct).ConfigureAwait(false);
                    continue;
                }
                state.NextRequest = now.AddMilliseconds(limitedSource ? 1000 : 250);
                if (searchInterval)
                {
                    state.NextSearch = now.AddSeconds(10);
                }
                break;
            }
            sent = true;
            var response = await send(request, ct).ConfigureAwait(false);
            var blocked = response.StatusCode == HttpStatusCode.Forbidden
                || response.Headers.TryGetValues("cf-mitigated", out var headers)
                   && headers.Any(value => value.Equals("challenge", StringComparison.OrdinalIgnoreCase));
            var softLimit = false;
            try
            {
                if (!blocked && playback
                    && (response.IsSuccessStatusCode || response.StatusCode is HttpStatusCode.TooManyRequests
                        or HttpStatusCode.ServiceUnavailable)
                    && response.Content.Headers.ContentLength is null or <= MaxPlaybackHtmlBytes
                    && string.Equals(response.Content.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase))
                {
                    await response.Content.LoadIntoBufferAsync(MaxPlaybackHtmlBytes, ct).ConfigureAwait(false);
                    var html = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    softLimit = girigiri && response.IsSuccessStatusCode && IsSearchIntervalNotice(html);
                    blocked = !softLimit && IsVerificationPage(html);
                }
            }
            catch (HttpRequestException) when (response.StatusCode == HttpStatusCode.TooManyRequests && !ct.IsCancellationRequested)
            {
                // The status and Retry-After still apply when the response body cannot be read.
            }
            catch
            {
                response.Dispose();
                throw;
            }
            if (response.StatusCode == HttpStatusCode.TooManyRequests || blocked || softLimit)
            {
                now = _time.GetUtcNow();
                var status = blocked && (playback || response.StatusCode != HttpStatusCode.TooManyRequests)
                    ? HttpStatusCode.Forbidden : HttpStatusCode.TooManyRequests;
                var retry = response.Headers.RetryAfter;
                var seconds = retry?.Delta?.TotalSeconds ?? (softLimit ? 10 :
                    response.StatusCode == HttpStatusCode.TooManyRequests ? 60 : 5);
                var until = retry?.Date ?? now.AddSeconds(Math.Clamp(seconds, 1, (DateTimeOffset.MaxValue - now).TotalSeconds - 1));
                if (until <= now)
                {
                    until = now.AddSeconds(1);
                }
                state.Blocked = new ProviderAccessException(status, until);
                if (softLimit)
                {
                    logger.LogInformation("Provider HTTP {Stage} {Host} displayed a search interval notice (status {ResponseStatus}).",
                        stage, host, (int)response.StatusCode);
                }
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
            if (gateHeld)
            {
                state.Gate.Release();
            }
        }
    }

    private static bool IsSearchIntervalNotice(string html)
    {
        var message = WebUtility.HtmlDecode(html);
        return (message.Contains("不要頻繁操作", StringComparison.Ordinal) || message.Contains("不要频繁操作", StringComparison.Ordinal))
            && (message.Contains("搜索時間間隔", StringComparison.Ordinal) || message.Contains("搜索时间间隔", StringComparison.Ordinal)
                || message.Contains("搜尋時間間隔", StringComparison.Ordinal));
    }

    private static bool IsVerificationPage(string html)
    {
        if (html.Contains("/cdn-cgi/challenge-platform/", StringComparison.OrdinalIgnoreCase)
            && (html.Contains("<title>Just a moment", StringComparison.OrdinalIgnoreCase)
                || html.Contains("cf-chl-", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var message = WebUtility.HtmlDecode(html);
        return (message.Contains("安全验证", StringComparison.Ordinal) && message.Contains("请完成验证", StringComparison.Ordinal))
            || (message.Contains("安全驗證", StringComparison.Ordinal) && message.Contains("請完成驗證", StringComparison.Ordinal))
            || (message.Contains("因访问过多", StringComparison.Ordinal) && message.Contains("【继续访问】", StringComparison.Ordinal));
    }
}

internal sealed class ProviderRequestHandler(ProviderRequestPolicy policy, ILogger<ProviderRequestHandler> logger, bool media)
    : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        => policy.SendAsync(request, media, base.SendAsync, logger, cancellationToken);
}
