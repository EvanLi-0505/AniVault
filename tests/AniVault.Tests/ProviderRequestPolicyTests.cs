using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using AniVault.Composition;
using AniVault.Metadata;
using AniVault.Metadata.Providers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace AniVault.Tests;

public class ProviderRequestPolicyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rate_Limit_Is_Shared_By_Provider_Stages_And_Spares_Media_Requests(bool dateHeader)
    {
        var clock = new ManualClock();
        var policy = new ProviderRequestPolicy(clock);
        var requests = 0;
        Task<HttpResponseMessage> Limited(HttpRequestMessage _, CancellationToken ct)
        {
            requests++;
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = dateHeader ? new RetryConditionHeaderValue(clock.Now.AddSeconds(30))
                : new RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
            return Task.FromResult(response);
        }
        using (ProviderRequestPolicy.Begin("source", ProviderStage.Search))
        using (var request = new HttpRequestMessage(HttpMethod.Get, "https://catalog.example/search"))
        {
            var pause = await Assert.ThrowsAsync<ProviderAccessException>(() =>
                policy.SendAsync(request, false, Limited, NullLogger.Instance, CancellationToken.None));
            Assert.Equal(clock.Now.AddSeconds(30), pause.RetryAt);
        }
        using var playback = ProviderRequestPolicy.Begin("source", ProviderStage.StreamAddress, allowBrowserRetry: true);
        using var address = new HttpRequestMessage(HttpMethod.Get, "https://api.example/stream");
        await Assert.ThrowsAsync<ProviderAccessException>(() =>
            policy.SendAsync(address, false, Limited, NullLogger.Instance, CancellationToken.None));
        Assert.Equal(1, requests);
        using var media = await policy.SendAsync(address, true, Ok, NullLogger.Instance, CancellationToken.None);
        clock.Now = clock.Now.AddSeconds(30);
        using var retried = await policy.SendAsync(address, false, Ok, NullLogger.Instance, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, retried.StatusCode);
    }

    [Fact]
    public async Task GirigiriHtmlSearchNoticeStartsSourceCooldownEvenWithHttp200()
    {
        var clock = new ManualClock();
        var policy = new ProviderRequestPolicy(clock);
        const string source = "playback:Girigiri:api.example";
        using var searchRequest = new HttpRequestMessage(HttpMethod.Get, "https://api.example/search");
        using (ProviderRequestPolicy.Begin(source, ProviderStage.Search))
        {
            var pause = await Assert.ThrowsAsync<ProviderAccessException>(() =>
                policy.SendAsync(searchRequest, false, (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("<p>請不要頻繁操作，搜索時間間隔為10秒</p>", System.Text.Encoding.UTF8, "text/html"),
                }), NullLogger.Instance, CancellationToken.None));
            Assert.Equal(HttpStatusCode.TooManyRequests, pause.StatusCode);
            Assert.Equal(clock.Now.AddSeconds(10), pause.RetryAt);
        }

        using var episodeRequest = new HttpRequestMessage(HttpMethod.Get, "https://website.example/detail");
        using var detail = ProviderRequestPolicy.Begin(source, ProviderStage.Episodes, allowBrowserRetry: true);
        await Assert.ThrowsAsync<ProviderAccessException>(() =>
            policy.SendAsync(episodeRequest, false, (_, _) => throw new InvalidOperationException("Cooldown was bypassed."),
                NullLogger.Instance, CancellationToken.None));
        clock.Now = clock.Now.AddSeconds(10);
        using var reply = await policy.SendAsync(episodeRequest, false, Ok, NullLogger.Instance, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
    }

    [Fact]
    public async Task GirigiriSearchSpacingAllowsEpisodeDetailBetweenSearches()
    {
        var clock = new ManualClock();
        var policy = new ProviderRequestPolicy(clock);
        const string source = "playback:Girigiri:api.example";
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.example/search");
        using var search = ProviderRequestPolicy.Begin(source, ProviderStage.Search);
        using var first = await policy.SendAsync(request, false, Ok, NullLogger.Instance, CancellationToken.None);
        using var waitingSearch = new CancellationTokenSource();
        var pending = policy.SendAsync(request, false, (_, _) => throw new InvalidOperationException("Search was sent too early."),
            NullLogger.Instance, waitingSearch.Token);
        clock.Now = clock.Now.AddSeconds(1);
        using (ProviderRequestPolicy.Begin(source, ProviderStage.Episodes))
        using (var details = await policy.SendAsync(request, false, Ok, NullLogger.Instance, CancellationToken.None)
                   .WaitAsync(TimeSpan.FromSeconds(2)))
        {
            Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        }
        waitingSearch.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        clock.Now = clock.Now.AddSeconds(9);
        using var next = await policy.SendAsync(request, false, Ok, NullLogger.Instance, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
    }

    [Fact]
    public async Task Challenge_Suppresses_Automatic_Requests_And_Allows_Later_Manual_Check()
    {
        var clock = new ManualClock();
        var policy = new ProviderRequestPolicy(clock);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://source.example/episodes");
        using (ProviderRequestPolicy.Begin("source", ProviderStage.Episodes))
        {
            var pause = await Assert.ThrowsAsync<ProviderAccessException>(() =>
                policy.SendAsync(request, false, (_, _) =>
                {
                    var challenge = new HttpResponseMessage(HttpStatusCode.OK);
                    challenge.Headers.Add("cf-mitigated", "challenge");
                    return Task.FromResult(challenge);
                }, NullLogger.Instance, CancellationToken.None));
            Assert.Equal(HttpStatusCode.Forbidden, pause.StatusCode);
            clock.Now = clock.Now.AddMinutes(2);
            await Assert.ThrowsAsync<ProviderAccessException>(() =>
                policy.SendAsync(request, false, (_, _) => throw new InvalidOperationException("Automatic request escaped."),
                    NullLogger.Instance, CancellationToken.None));
        }
        using var manual = ProviderRequestPolicy.Begin("source", ProviderStage.Episodes, allowBrowserRetry: true);
        using var reply = await policy.SendAsync(request, false, Ok, NullLogger.Instance, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Playback_Html_Verification_Pauses_The_Source_After_The_Wait(HttpStatusCode status)
    {
        var clock = new ManualClock();
        var policy = new ProviderRequestPolicy(clock);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://source.example/details");
        const string scope = "playback:Sakura:source.example";
        using (ProviderRequestPolicy.Begin(scope, ProviderStage.Episodes))
        {
            var pause = await Assert.ThrowsAsync<ProviderAccessException>(() =>
                policy.SendAsync(request, false, (_, _) =>
                {
                    var response = new HttpResponseMessage(status)
                    {
                        Content = new StringContent("""
                            <title>Just a moment...</title><script src="/cdn-cgi/challenge-platform/test"></script>
                            """, System.Text.Encoding.UTF8, "text/html"),
                    };
                    response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
                    return Task.FromResult(response);
                }, NullLogger.Instance, CancellationToken.None));
            Assert.Equal(HttpStatusCode.Forbidden, pause.StatusCode);
            Assert.Equal(clock.Now.AddSeconds(30), pause.RetryAt);
        }

        clock.Now = clock.Now.AddMinutes(2);
        using (ProviderRequestPolicy.Begin(scope, ProviderStage.StreamAddress))
        {
            await Assert.ThrowsAsync<ProviderAccessException>(() =>
                policy.SendAsync(request, false, (_, _) => throw new InvalidOperationException("Automatic retry escaped"),
                    NullLogger.Instance, CancellationToken.None));
        }
        using var manual = ProviderRequestPolicy.Begin(scope, ProviderStage.StreamAddress, allowBrowserRetry: true);
        using var reply = await policy.SendAsync(request, false, Ok, NullLogger.Instance, CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, reply.StatusCode);
    }

    [Fact]
    public async Task Playback_Ordinary_Html_With_Verification_Text_Is_Still_Readable()
    {
        var policy = new ProviderRequestPolicy();
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://source.example/details");
        using var lookup = ProviderRequestPolicy.Begin("playback:Sakura:source.example", ProviderStage.Episodes);
        const string html = "<title>验证</title><p>A show about a captcha and browser verification.</p>";
        using var response = await policy.SendAsync(request, false, (_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(html, System.Text.Encoding.UTF8, "text/html"),
            }), NullLogger.Instance, CancellationToken.None);
        Assert.Equal(html, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Playback_Still_Honors_RetryAfter_When_Html_Cannot_Be_Read()
    {
        var clock = new ManualClock();
        var policy = new ProviderRequestPolicy(clock);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://source.example/details");
        using var lookup = ProviderRequestPolicy.Begin("playback:Sakura:source.example", ProviderStage.Episodes);
        var pause = await Assert.ThrowsAsync<ProviderAccessException>(() =>
            policy.SendAsync(request, false, (_, _) =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new UnreadableHtml() };
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(25));
                return Task.FromResult(response);
            }, NullLogger.Instance, CancellationToken.None));
        Assert.Equal(HttpStatusCode.TooManyRequests, pause.StatusCode);
        Assert.Equal(clock.Now.AddSeconds(25), pause.RetryAt);
    }

    private sealed class UnreadableHtml : HttpContent
    {
        public UnreadableHtml() => Headers.ContentType = new MediaTypeHeaderValue("text/html");
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => Task.FromException(new HttpRequestException("Fixture response body is unavailable."));
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Fact]
    public async Task Concurrent_Calls_Share_One_Request_Even_If_One_Waiter_Cancels()
    {
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        var flight = new SharedProviderOperation<string, int>();
        Task<int> Fetch(CancellationToken ct)
        {
            Interlocked.Increment(ref requests);
            return pending.Task.WaitAsync(ct);
        }
        using var caller = new CancellationTokenSource();
        var first = flight.RunAsync("same title", Fetch, caller.Token);
        var second = flight.RunAsync("same title", Fetch, CancellationToken.None);
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        pending.SetResult(42);
        Assert.Equal(42, await second);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task Canceling_The_Last_Waiter_Cancels_The_Shared_Provider_Operation()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var flight = new SharedProviderOperation<string, int>();
        using var caller = new CancellationTokenSource();
        var result = flight.RunAsync("episode", async token =>
        {
            using var registration = token.Register(() => canceled.TrySetResult());
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return 0;
        }, caller.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        caller.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result);
        await canceled.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(42, await flight.RunAsync("episode", _ => Task.FromResult(42), CancellationToken.None));
    }

    [Fact]
    public async Task Metadata_Deadline_Includes_Reading_The_Body()
    {
        var http = new ProviderHttp(new SlowBodyFactory(), "Fixture");
        var failure = await Assert.ThrowsAsync<MetadataProviderException>(() =>
            http.GetJsonAsync("https://fixture.example/catalog", CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(3)));
        Assert.Contains("time", failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Metadata_Client_Disables_Automatic_Redirects()
    {
        var services = new ServiceCollection();
        services.AddMetadataServices("fixture");
        using var provider = services.BuildServiceProvider();
        var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(ProviderHttp.HttpClientName);
        while (handler is DelegatingHandler { InnerHandler: { } inner })
        {
            handler = inner;
        }
        Assert.False(Assert.IsType<HttpClientHandler>(handler).AllowAutoRedirect);
    }

    private static Task<HttpResponseMessage> Ok(HttpRequestMessage _, CancellationToken ct)
        => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 4, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class SlowBodyFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler()) { Timeout = TimeSpan.FromMilliseconds(100) };

        private sealed class Handler : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new SlowBody()) });
        }

        private sealed class SlowBody : MemoryStream
        {
            public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
                => await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }
}
