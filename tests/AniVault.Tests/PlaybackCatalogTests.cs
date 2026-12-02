using System.Net;
using System.Threading;
using AniVault.Models;
using AniVault.Playback;
using AniVault.Services;
using AniVault.ViewModels;

namespace AniVault.Tests;

public sealed class PlaybackCatalogTests
{
    [Fact]
    public async Task Disabled_Blocks_Feed_Requests_And_Browser_Launch()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var calls = 0;
        var http = new FakeHttpClientFactory().OnRequest("example.com", _ =>
        {
            calls++;
            return """{"episodes": []}""";
        });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        Assert.True(await catalog.IsEnabledAsync());
        await settings.SetAsync(SettingKeys.OnlineWatchEnabled, "false");

        var source = new PlaybackSource("Custom", null, "https://example.com/?title={title}");
        Assert.Empty(await catalog.SearchAsync([source], "Example", CancellationToken.None));
        Assert.False(await new PlaybackLauncher(catalog).OpenAsync(new Uri("https://example.com/video.mp4")));
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData("http://example.com/?q={title}")]
    [InlineData("https://{title}.example.com/")]
    [InlineData("https://example.com/#{title}")]
    [InlineData("https://user:pass@example.com/?q={title}")]
    public void Add_Source_Blocks_Unsafe_Templates(string address)
        => Assert.False(PlaybackCatalog.IsValidSource(new CustomPlaybackSource("Custom", address)));

    [Fact]
    public async Task Website_Source_Opens_With_An_Encoded_Title_And_Is_Not_Contacted_In_Search()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new FakeHttpClientFactory().OnRequest("example.com", _ =>
            throw new InvalidOperationException("A browser-only source must not be fetched."));
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        await catalog.SaveCustomSourcesAsync([new("Website", "https://example.com/find?name={title}", BrowserOnly: true)]);
        var site = (await catalog.GetSourcesAsync()).First();
        var result = Assert.Single(await catalog.SearchAsync([site], "A & B", CancellationToken.None));

        Assert.False(result.Failed);
        Assert.Empty(result.Episodes);
        Assert.Equal("?name=A%20%26%20B", site.BuildBrowserLink("A & B")!.Query);
    }

    [Fact]
    public async Task Auto_Selects_Available_Source_And_Manual_Switch_Keeps_Episodes_Separate()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var factory = new FakeHttpClientFactory()
            .On("down.example", "{}", HttpStatusCode.BadGateway)
            .OnRequest("first.example", request =>
            {
                Assert.Equal("?title=A%20%26%20B", request.RequestUri!.Query);
                return """
                    {"episodes":[
                        {"number":2,"title":"Episode 2","url":"https://first.example/2.mp4"},
                        {"number":1,"title":"Episode 1","url":"https://first.example/1.mp4"},
                        {"number":3,"title":"Rejected","url":"file:///C:/private.mp4"}
                    ]}
                    """;
            })
            .On("second.example", """{"episodes":[{"number":1,"title":"Other source","url":"https://second.example/1"}]}""");
        var catalog = new PlaybackCatalog(factory, settings, new SecureSettingsService(settings));
        await catalog.SaveCustomSourcesAsync([
            new("Down", "https://down.example/api?title={title}"),
            new("First", "https://first.example/api?title={title}"),
            new("Second", "https://second.example/api?title={title}")
        ]);
        var launcher = new FakeLauncher();
        var native = new FakeNativeLauncher();
        var panel = new PlaybackViewModel(catalog, launcher, native, new LocalizationService(settings),
            new EmptyCache(), new DialogService());

        await panel.LoadAsync("A & B");
        Assert.Empty(panel.Episodes);
        Assert.False(panel.HasLookedUp);
        Assert.Equal(panel.Sources.Count + 1, panel.SourceOptions.Count);
        panel.SourcePreference = panel.Sources.Single(s => s.Name == "Second");
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal("Second", panel.SelectedSource!.Name);
        Assert.Equal("Other source", Assert.Single(panel.Episodes).Title);
        panel.SourcePreference = panel.SourceOptions[0];
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal("First", panel.SelectedSource!.Name);
        Assert.Equal([1, 2], panel.Episodes.Select(e => e.Number!.Value));
        await panel.OpenEpisodeCommand.ExecuteAsync(panel.Episodes[0]);
        Assert.Equal(1, native.OpenedEpisode!.Number);
        Assert.Equal(2, native.Queue!.Entries.Count);
        Assert.Null(launcher.Opened);

        panel.SelectedSource = panel.Sources.Single(s => s.Name == "Second");
        var alternate = Assert.Single(panel.Episodes);
        await panel.OpenEpisodeCommand.ExecuteAsync(alternate);
        Assert.Equal("second.example", launcher.Opened!.Host);
        panel.SelectedSource = panel.Sources[0];
        Assert.Empty(panel.Episodes);
        Assert.NotNull(panel.Message);
    }

    [Theory]
    [InlineData(PlaybackProvider.Sakura, "/vch/Example.html", "/v/42.html", "/p/42-1-3.html",
        """<div class="module-card-item-title"><a href="/v/42.html"><strong>Example</strong></a></div>""",
        """<a class="module-play-list-link" href="/p/42-1-3.html" title="Episode">03</a>""")]
    [InlineData(PlaybackProvider.Fengche, "/u/?wd=Example", "/p/42/", "/v/42-1-3/",
        """<a title="Example" href="/p/42/" >""",
        """<a href="/v/42-1-3/" onclick="play(this)" id="example">03</a>""")]
    public async Task Website_Episode_Sources_Expose_Numbered_Browser_Links(PlaybackProvider provider, string searchPath,
        string detailsPath, string episodePath, string searchHtml, string episodeHtml)
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new FakeHttpClientFactory().OnContent(searchPath, searchHtml, "text/html")
            .OnContent(detailsPath, episodeHtml, "text/html");
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = (await catalog.GetSourcesAsync()).Single(item => item.Provider == provider);

        var result = Assert.Single(await catalog.SearchAsync([source], "Example", CancellationToken.None));
        var episode = Assert.Single(result.Episodes);
        Assert.Equal(3, episode.Number);
        Assert.Equal(episodePath, episode.Url.AbsolutePath);
        Assert.False(episode.CanPlayInApp);
    }

    [Fact]
    public async Task YouTube_Search_Uses_Official_Channel_And_Auto_Loads_Only_An_Exact_Playlist()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        const string museChannel = "UCGbshtvS9t-8CW11W7TooQg";
        var factory = new FakeHttpClientFactory()
            .OnRequest("youtube/v3/search", request =>
            {
                Assert.Contains($"channelId={museChannel}", request.RequestUri!.Query);
                Assert.DoesNotContain("demo-key", request.RequestUri.Query);
                Assert.Equal("demo-key", Assert.Single(request.Headers.GetValues("x-goog-api-key")));
                return """
                    {"items":[
                      {"id":{"playlistId":"season2"},"snippet":{"channelId":"UCGbshtvS9t-8CW11W7TooQg","title":"Example Season 2"}},
                      {"id":{"playlistId":"correct"},"snippet":{"channelId":"UCGbshtvS9t-8CW11W7TooQg","title":"Example [ENG SUB]"}},
                      {"id":{"playlistId":"other"},"snippet":{"channelId":"anotherChannel","title":"Example"}}
                    ]}
                    """;
            })
            .On("playlistId=correct", """
                {"items":[
                  {"snippet":{"title":"Episode 1","resourceId":{"videoId":"dQw4w9WgXcQ"}}},
                  {"snippet":{"title":"Private video","resourceId":{"videoId":"A0123456789"}}},
                  {"snippet":{"title":"Bad ID","resourceId":{"videoId":"?v=invalid!"}}}
                ]}
                """);
        var catalog = new PlaybackCatalog(factory, settings, new SecureSettingsService(settings));
        await catalog.SaveYouTubeKeyAsync("demo-key");
        var muse = (await catalog.GetSourcesAsync()).Single(s => s.ChannelId == museChannel);
        var result = Assert.Single(await catalog.SearchAsync([muse], "Example", CancellationToken.None));

        Assert.Equal("correct", result.LoadedPlaylist!.Id);
        Assert.Equal(2, result.Playlists.Count);
        Assert.Equal("www.youtube.com", Assert.Single(result.Episodes).Url.Host);
    }

    [Fact]
    public async Task Feed_Allows_Named_Https_Lines_Without_A_Separate_Page_Url()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new FakeHttpClientFactory().On("example.com", """
            {"episodes":[{"number":1,"title":"Example episode","streams":[
              {"name":"HLS","url":"https://cdn.example.com/opaque?id=1"},
              {"name":"MP4","url":"https://cdn.example.com/ep1.mp4"},
              {"name":"Unencrypted","url":"http://cdn.example.com/ep1.mp4"},
              {"name":"Duplicate","url":"https://cdn.example.com/ep1.mp4"}
            ]}]}
            """);
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = new PlaybackSource("Custom", null, "https://example.com/?title={title}");

        var result = Assert.Single(await catalog.SearchAsync([source], "Example", CancellationToken.None));
        var episode = Assert.Single(result.Episodes);
        Assert.True(episode.CanPlayInApp);
        Assert.Equal(["HLS", "MP4"], episode.NativeStreams.Select(s => s.Name));
        Assert.Equal(episode.NativeStreams[0].Url, episode.Url);
    }

    [Fact]
    public async Task Local_Episode_Choice_Finds_And_Opens_The_Built_In_Source_Without_A_Link()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var searches = 0;
        var http = new FakeHttpClientFactory()
            .OnRequest("search_animes", request =>
            {
                searches++;
                Assert.True(request.Headers.Contains("apikey"));
                return """[{"id":25,"title":"Example Anime"}]""";
            })
            .On("get_anime_detail", """
                {"sources":[
                  {"name":"Main","episodes":[{"id":77,"title":"Beginning","kind":"main","episode_number":1.00}]},
                  {"name":"Alternate","episodes":[{"id":77,"title":"Beginning","kind":"main","episode_number":1}]}
                ]}
                """)
            .On("issue-web-playback", """
                {"candidates":[
                  {"source_name":"Main","url":"https://cdn.example/main.mp4"},
                  {"source_name":"Alternate","url":"https://cdn.example/alternate.m3u8"}
                ]}
                """);
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var browser = new FakeLauncher();
        var native = new FakeNativeLauncher();
        var panel = new PlaybackViewModel(catalog, browser, native, new LocalizationService(settings),
            new EmptyCache(), new DialogService());

        await panel.LoadAsync("Example Anime", episodeCount: 1);
        var localChoice = Assert.Single(panel.EpisodeChoices);
        Assert.Null(localChoice.Episode);
        Assert.Equal(0, searches);

        await panel.OpenChoiceCommand.ExecuteAsync(localChoice);

        Assert.Equal(1, searches);
        Assert.Equal("Beginning", Assert.Single(panel.EpisodeChoices).Title);
        var lines = Assert.Single(native.Queue!.Entries).Lines;
        Assert.Equal(["Main", "Alternate"], lines.Select(line => line.ChoiceLabel));
        Assert.Equal("/alternate.m3u8", (await catalog.ResolveStreamAsync(lines[1].Stream, CancellationToken.None))!.AbsolutePath);
        Assert.Null(browser.Opened);

        await settings.SetAsync(SettingKeys.OnlineWatchEnabled, "false");
        Assert.Null(await catalog.ResolveStreamAsync(lines[1].Stream, CancellationToken.None));
    }

    [Fact]
    public async Task Girigiri_Alias_Match_Lists_Subtitle_Lines_And_Resolves_A_Public_Episode()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new FakeHttpClientFactory()
            .On("get_list", """{"info":{"rows":[{"vod_id":42,"vod_name":"Alternate name"}]}}""")
            .On("/GV42/", """
                <div class="anthology-tab nav"><div class="swiper-wrapper">
                    <a class="swiper-slide"><i class="icon"></i>&nbsp;繁中<span class="badge">1</span></a>
                    <a class="swiper-slide"><i class="icon"></i>&nbsp;简中<span class="badge">1</span></a>
                </div></div>
                <a href="/playGV42-1-1/">01</a><a href="/playGV42-2-1/">01</a><a href="/playGV45-1-2/">02</a>
                """)
            .On("/playGV42-2-1/", """
                <script>var player_aaaa={"encrypt":0,"url":"https://cdn.example/stream.m3u8"}</script>
                """);
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = (await catalog.GetSourcesAsync()).Single(item => item.Provider == PlaybackProvider.Girigiri);

        var result = Assert.Single(await catalog.SearchAsync([source], "Library title", CancellationToken.None, ["Alternate name"]));
        var episode = Assert.Single(result.Episodes);
        Assert.Equal(["繁中", "简中"], episode.NativeStreams.Select(stream => stream.Name));
        Assert.Equal("/stream.m3u8",
            (await catalog.ResolveStreamAsync(episode.NativeStreams[1], CancellationToken.None))!.AbsolutePath);

        var native = new FakeNativeLauncher();
        var panel = new PlaybackViewModel(catalog, new FakeLauncher(), native, new LocalizationService(settings),
            new EmptyCache(), new DialogService());
        await panel.LoadAsync("Library title", 1, [new Episode { EpisodeNumber = 1, Title = "A named first episode" }],
            ["Alternate name"]);
        await panel.OpenChoiceCommand.ExecuteAsync(Assert.Single(panel.EpisodeChoices));
        Assert.Equal("A named first episode", Assert.Single(native.Queue!.Entries).DisplayTitle);
        panel.SelectedSource = panel.Sources.Single(item => item.Provider == PlaybackProvider.Xifan);
        Assert.Contains(panel.SelectedSource.Name, panel.Message);
    }

    private sealed class FakeLauncher : IPlaybackLauncher
    {
        public Uri? Opened { get; private set; }
        public Task<bool> OpenAsync(Uri url)
        {
            Opened = url;
            return Task.FromResult(true);
        }
    }

    private sealed class FakeNativeLauncher : INativePlaybackLauncher
    {
        public NativePlaybackQueue? Queue { get; private set; }
        public PlaybackEpisode? OpenedEpisode { get; private set; }

        public Task<bool> OpenAsync(NativePlaybackQueue queue, PlaybackEpisode episode)
        {
            Queue = queue;
            OpenedEpisode = episode;
            return Task.FromResult(true);
        }

        public void CloseOnline() { }
    }

    private sealed class EmptyCache : IPlaybackCache
    {
        public Task<OfflineSeason> LoadAsync(int mediaId) => Task.FromResult(new OfflineSeason(null, []));
        public Task<IReadOnlyList<int>> ProbeQualitiesAsync(NativePlaybackQueue queue, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<int>>([]);
        public Task<PlaybackCacheResult> DownloadAsync(int mediaId, string destination, NativePlaybackQueue queue,
            IProgress<PlaybackCacheProgress> progress, CancellationToken cancellationToken, int? height = null) => throw new NotSupportedException();
    }
}
