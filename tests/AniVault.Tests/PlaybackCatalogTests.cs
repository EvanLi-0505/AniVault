using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using AniVault.Models;
using AniVault.Playback;
using AniVault.Services;
using AniVault.ViewModels;

namespace AniVault.Tests;

public sealed class PlaybackCatalogTests
{
    [Fact]
    public async Task DownloadDefaultsPreferExistingWorkFolderThenRememberedThenValidDefault()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        var http = new FakeHttpClientFactory();
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var cache = new PlaybackCache(library.Paths, catalog, http);
        var workFolder = Directory.CreateDirectory(Path.Combine(library.DataDirectory, "Work downloads")).FullName;
        var workSeason = Directory.CreateDirectory(Path.Combine(workFolder, "Season")).FullName;
        var defaultFolder = Directory.CreateDirectory(Path.Combine(library.DataDirectory, "Default downloads")).FullName;
        var recentFolder = Directory.CreateDirectory(Path.Combine(library.DataDirectory, "Last downloads")).FullName;
        await OfflineDownloadFolders.SaveAsync(library.Paths, 1, workSeason, CancellationToken.None);
        await new DownloadDefaults(defaultFolder, ReuseFolder: true, Archive: true).SaveAsync(settings);

        var picker = new TestDownloadLauncher(recentFolder);
        var first = NewPanel();
        await first.LoadAsync("Fixture", mediaId: 2);
        await first.OpenDownloadWindowCommand.ExecuteAsync(null);
        Assert.Equal(defaultFolder, first.DownloadDestination);
        Assert.True(first.CreateDownloadArchive);
        await first.ChooseDownloadFolderCommand.ExecuteAsync(null);
        Assert.Equal(recentFolder, await settings.GetAsync(DownloadDefaults.LastFolderKey));

        var restarted = NewPanel();
        await restarted.LoadAsync("Fixture", mediaId: 2);
        await restarted.OpenDownloadWindowCommand.ExecuteAsync(null);
        Assert.Equal(recentFolder, restarted.DownloadDestination);
        restarted.CreateDownloadArchive = false;
        Directory.Delete(recentFolder);
        await restarted.OpenDownloadWindowCommand.ExecuteAsync(null);
        Assert.Equal(defaultFolder, restarted.DownloadDestination);
        Assert.False(restarted.CreateDownloadArchive);
        Directory.Delete(defaultFolder);
        await restarted.OpenDownloadWindowCommand.ExecuteAsync(null);
        Assert.Null(restarted.DownloadDestination);

        var anotherRecent = Directory.CreateDirectory(Path.Combine(library.DataDirectory, "Another remembered download")).FullName;
        await settings.SetAsync(DownloadDefaults.LastFolderKey, anotherRecent);
        var work = NewPanel();
        await work.LoadAsync("Fixture with existing episodes", mediaId: 1);
        await work.OpenDownloadWindowCommand.ExecuteAsync(null);
        Assert.Equal(workFolder, work.DownloadDestination);

        PlaybackViewModel NewPanel() => new(catalog, new FakeLauncher(), new FakeNativeLauncher(),
            new LocalizationService(settings), cache, picker, settings: settings);
    }

    [Theory]
    [InlineData("Playback.Jocy", "https://jcyapp.cn/")]
    [InlineData("Playback.OmoFun", "https://www.omofuna.com/search/%E8%BD%BB%E6%9D%BE%E7%86%8A-------------.html")]
    [InlineData("Playback.Jiandan", "https://www.jiandandm.com/search/%E8%BD%BB%E6%9D%BE%E7%86%8A-------------.html")]
    [InlineData("Playback.OrangeAnime", "https://www.mgnacg.com/")]
    [InlineData("Playback.LmmAnime", "https://www.lmm21.com/")]
    [InlineData("Playback.HuaziAnime", "https://www.huazidm.com/")]
    [InlineData("Playback.AnimeRepublicDirectory", "https://dmghg1.com/")]
    [InlineData("Playback.Mengdao", "https://www.gpjda.com/")]
    [InlineData("Playback.Kiku", "https://www.dmmiku.com/")]
    [InlineData("Playback.AnimeBus", "https://dmbus.cc/")]
    [InlineData("Playback.MxAnime", "https://www.dcc3.com/")]
    [InlineData("Playback.Moonci", "https://www.moonci.com/")]
    [InlineData("Playback.AkiAnime", "https://www.akianime.cc/")]
    [InlineData("Playback.AnimeSeven", "https://anime7.top/")]
    public async Task BuiltInBrowserShortcutsHandOffToBrowserWithoutEpisodeRequests(string sourceKey, string expected)
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var requests = 0;
        var http = new FakeHttpClientFactory().OnRequest("https://", _ => { requests++; return ""; });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var browser = new FakeLauncher();
        var panel = new PlaybackViewModel(catalog, browser, new FakeNativeLauncher(), new LocalizationService(settings),
            new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("轻松熊", episodeCount: 1);
        var source = panel.Sources.Single(source => source.NameKey == sourceKey);
        Assert.True(source.IsBrowserOnly);
        Assert.False(source.IsPreset);
        Assert.False(source.AutoLoadEpisodes);
        panel.SourcePreference = source;

        await panel.FindCommand.ExecuteAsync(null);
        Assert.Empty(panel.Episodes);
        Assert.Null(browser.Opened);
        await panel.OpenChannelCommand.ExecuteAsync(null);
        Assert.Equal(expected, browser.Opened?.AbsoluteUri);
        Assert.Equal(0, requests);
    }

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
    public async Task BuiltIn_Origin_Controls_Search_Episodes_And_Stream_Resolution()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new FakeHttpClientFactory()
            .OnContent("mirror.example/u/?wd=Example", """<a title="Example" href="/p/42/" >""", "text/html")
            .OnContent("mirror.example/p/42/", """<a href="/v/42-1-3/" onclick="play(this)" id="episode">03</a>""", "text/html")
            .OnContent("mirror.example/v/42-1-3/", """<script>player_aaaa={"encrypt":0,"url":"https://cdn.example.org/episode.m3u8"}</script>""",
                "text/html");
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var original = (await catalog.GetBuiltInSourcesAsync()).Single(item => item.Original.Provider == PlaybackProvider.Fengche);
        Assert.False(await catalog.SaveBuiltInSourceAsync(original.Id, new("https://mirror.example/some/path")));
        Assert.True(await catalog.SaveBuiltInSourceAsync(original.Id,
            new("https://mirror.example/", IsPreset: true, AutoLoadEpisodes: true)));

        var saved = (await catalog.GetBuiltInSourcesAsync()).Single(item => item.Id == original.Id);
        Assert.Equal(original.Original.BrowserTemplate, saved.Original.BrowserTemplate);
        Assert.True(saved.Current.IsPreset);
        Assert.True(saved.Current.AutoLoadEpisodes);
        Assert.Equal("https://mirror.example/u/?wd=Example", saved.Current.BuildBrowserLink("Example")!.AbsoluteUri);
        var source = Assert.Single(await catalog.GetSourcesAsync(), item => item.Provider == PlaybackProvider.Fengche);
        var lookup = Assert.Single(await catalog.SearchAsync([source], "Example", CancellationToken.None));
        var episode = Assert.Single(lookup.Episodes);
        Assert.Equal("https://mirror.example/v/42-1-3/", episode.Url.AbsoluteUri);
        var stream = Assert.Single(episode.NativeStreams);
        Assert.Equal("https://cdn.example.org/episode.m3u8", (await catalog.ResolveStreamAsync(stream, CancellationToken.None))?.AbsoluteUri);
        Assert.Null(await catalog.ResolveStreamAsync(stream with { Url = new Uri("https://m.fcdm.org.cn/v/42-1-3/") }, CancellationToken.None));

        Assert.True(await catalog.SaveBuiltInSourceAsync(original.Id, new("https://mirror.example/", Disabled: true)));
        Assert.DoesNotContain(await catalog.GetSourcesAsync(), item => item.Provider == PlaybackProvider.Fengche);
        Assert.Null(await catalog.ResolveStreamAsync(stream, CancellationToken.None));
        Assert.True(await catalog.SaveBuiltInSourceAsync(original.Id, new()));
        Assert.Contains(await catalog.GetSourcesAsync(), item => item == original.Original);
    }

    [Fact]
    public async Task Clicking_A_Local_Episode_With_Unconfirmed_Title_Shows_A_Toast()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new FakeHttpClientFactory().On("/api.php/Vod/get_list", """
            {"info":{"rows":[{"vod_id":12,"vod_name":"Example Season Two"},{"vod_id":13,"vod_name":"Example Special"}]}}
            """);
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var lancer = new FakeNativeLauncher();
        var loc = new LocalizationService(settings);
        var panel = new PlaybackViewModel(catalog, new FakeLauncher(), lancer, loc, new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("Example", episodeCount: 1);
        panel.SourcePreference = panel.Sources.Single(source => source.Provider == PlaybackProvider.Girigiri);
        await panel.FindCommand.ExecuteAsync(null);

        Assert.True(panel.NeedsTitleConfirmation);
        await panel.OpenChoiceCommand.ExecuteAsync(Assert.Single(panel.EpisodeChoices));
        Assert.Equal(loc.Text("Playback.EpisodesNotLoaded"), panel.ToastMessage);
        Assert.Null(lancer.Queue);
        panel.ClosePlaybackPanel();
        Assert.Null(panel.ToastMessage);
    }

    [Fact]
    public async Task Presets_Stay_Local_Until_Lookup_And_A_Stalled_Source_Does_Not_Block_Playback()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new PresetHttpFactory();
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        await catalog.SaveCustomSourcesAsync([
            new("Stalled", "https://stall.example/?title={title}", IsPreset: true, AutoLoadEpisodes: true),
            new("Working", "https://working.example/?title={title}", IsPreset: true, AutoLoadEpisodes: true),
            new("Other line", "https://alternate.example/?title={title}", IsPreset: true, AutoLoadEpisodes: true),
            new("Manual", "https://manual.example/?title={title}", IsPreset: true),
            new("Website", "https://browser.example/?title={title}", BrowserOnly: true, IsPreset: true, AutoLoadEpisodes: true),
        ]);
        var native = new FakeNativeLauncher();
        var panel = new PlaybackViewModel(catalog, new FakeLauncher(), native, new LocalizationService(settings),
            new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("Example", episodeCount: 1);
        Assert.Empty(http.RequestedHosts);

        var loading = panel.LoadPresetEpisodesCommand.ExecuteAsync(null);
        try
        {
            await http.StalledStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.True(panel.IsLoadingPresets);
            Assert.False(panel.IsBusy);
            await loading.WaitAsync(TimeSpan.FromSeconds(11));
            Assert.Equal("Working", panel.SelectedSource!.Name);
            Assert.Equal(["alternate.example", "stall.example", "working.example"], http.RequestedHosts.Order());

            await panel.OpenChoiceCommand.ExecuteAsync(Assert.Single(panel.EpisodeChoices));
            var entry = Assert.Single(native.Queue!.Entries);
            Assert.Equal(["Working", "Other line"], entry.Lines.Select(line => line.SourceName));
            Assert.Contains(entry.Presets, item => item is { SourceName: "Stalled", State: PlaybackPresetState.Failed });
            Assert.Contains(entry.Presets, item => item is { SourceName: "Manual", State: PlaybackPresetState.NotLoaded });
            Assert.Contains(entry.Presets, item => item is { SourceName: "Website", State: PlaybackPresetState.Browser, Website.Host: "browser.example" });

            await settings.SetAsync(SettingKeys.OnlineWatchEnabled, "false");
            await panel.LoadAsync("Example", episodeCount: 1);
            await panel.LoadPresetEpisodesCommand.ExecuteAsync(null);
            Assert.Equal(3, http.RequestedHosts.Count);
        }
        finally
        {
            http.StalledResponse.TrySetCanceled();
        }
    }

    private sealed class PresetHttpFactory : IHttpClientFactory
    {
        public System.Collections.Concurrent.ConcurrentBag<string> RequestedHosts { get; } = [];
        public TaskCompletionSource StalledStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<HttpResponseMessage> StalledResponse { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public HttpClient CreateClient(string name) => new(new Handler(this));

        private sealed class Handler(PresetHttpFactory factory) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var host = request.RequestUri!.Host;
                factory.RequestedHosts.Add(host);
                if (host == "stall.example")
                {
                    factory.StalledStarted.TrySetResult();
                    return factory.StalledResponse.Task;
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($$"""{"episodes":[{"number":1,"title":"Episode 1","url":"https://{{host}}/episode.mp4"}]}"""),
                });
            }
        }
    }

    [Fact]
    public async Task BuiltIn_Api_Origin_Can_Be_Changed_Independently()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var factory = new FakeHttpClientFactory().OnRequest("new-api.example/rest/v1/rpc/search_animes", request =>
        {
            Assert.Equal("https://new-site.example", Assert.Single(request.Headers.GetValues("Origin")));
            return "[]";
        });
        var catalog = new PlaybackCatalog(factory, settings, new SecureSettingsService(settings));
        var original = (await catalog.GetBuiltInSourcesAsync()).Single(item => item.Original.Provider == PlaybackProvider.Xifan);
        Assert.True(await catalog.SaveBuiltInSourceAsync(original.Id, new("https://new-site.example/", "https://new-api.example/")));
        var current = (await catalog.GetSourcesAsync()).Single(item => item.Provider == PlaybackProvider.Xifan);
        Assert.False(Assert.Single(await catalog.SearchAsync([current], "Example", CancellationToken.None)).Failed);
        Assert.Equal("https://api.xifanacg.com/", original.Original.ApiOrigin);
    }

    [Fact]
    public async Task SavedDefaultStartsOnTheSameSourceAfterRenameAndFallsBackWhenDisabled()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var requests = 0;
        var factory = new FakeHttpClientFactory().OnRequest("default.example", _ =>
        {
            requests++;
            return """{"episodes":[{"number":1,"title":"Chosen episode","url":"https://default.example/1.mp4"}]}""";
        });
        var catalog = new PlaybackCatalog(factory, settings, new SecureSettingsService(settings));
        var source = new CustomPlaybackSource("Original feed", "https://default.example/?title={title}", Id: "stable-feed");
        await catalog.SaveCustomSourcesAsync([source]);
        Assert.True(await catalog.SetDefaultSourceAsync("custom:stable-feed"));
        await catalog.SaveCustomSourcesAsync([source with { Name = "Renamed feed" }]);
        await catalog.SaveSourceOrderAsync(["custom:stable-feed", "built-in:Playback.Xifan"]);
        var reopened = new PlaybackCatalog(factory, settings, new SecureSettingsService(settings));
        var panel = new PlaybackViewModel(reopened, new FakeLauncher(), new FakeNativeLauncher(),
            new LocalizationService(settings), new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("Example");
        Assert.Equal("Renamed feed", panel.SourcePreference!.Name);
        Assert.Equal(panel.SourcePreference, panel.SourceChoices[1].Source);
        Assert.Equal(panel.SourcePreference, panel.SelectedSource);
        Assert.Equal(0, requests);
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal("Chosen episode", Assert.Single(panel.Episodes).Title);
        Assert.Equal(1, requests);

        await reopened.SaveCustomSourcesAsync([source with { Disabled = true }]);
        Assert.False(await reopened.SetDefaultSourceAsync("custom:stable-feed"));
        await panel.LoadAsync("Another work");
        Assert.Equal(panel.SourceOptions[0], panel.SourcePreference);
        Assert.DoesNotContain(panel.SourceChoices, choice => choice.Source.Name == "Original feed");
        Assert.True(await reopened.SetDefaultSourceAsync(null));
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
            new EmptyCache(), new SeasonDownloadLauncher());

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
    [InlineData(PlaybackProvider.Sakura, "/vch/Example.html", "/v/42.html", "/p/42-1-3.html", true,
        """<div class="module-card-item-title"><a href="/v/42.html"><strong>Example</strong></a></div>""",
        """<a class="module-play-list-link" href="/p/42-1-3.html" title="Episode">03</a>""")]
    [InlineData(PlaybackProvider.Fengche, "/u/?wd=Example", "/p/42/", "/v/42-1-3/", true,
        """<a title="Example" href="/p/42/" >""",
        """<a href="/v/42-1-3/" onclick="play(this)" id="example">03</a>""")]
    [InlineData(PlaybackProvider.SakuraOne, "/search?q=Example", "/vod/42.html", "/vod-play/42/ep3.html", true,
        """<a href="/vod/42.html" target="_self" title="Example">Example</a>""",
        """<a class="current" title='第3集' href='/vod-play/42/ep3.html'>03</a>""")]
    [InlineData(PlaybackProvider.Jibi, "/index.php/vod/search.html?wd=Example", "/index.php/vod/detail/id/42.html",
        "/index.php/vod/play/id/42/sid/2/nid/3.html", true,
        """<div class="module-card-item-title"><a href="/index.php/vod/detail/id/42.html"><strong>Example</strong></a></div>""",
        """<a class="module-play-list-link" href="/index.php/vod/play/id/42/sid/2/nid/3.html">03</a>""")]
    [InlineData(PlaybackProvider.Senzhiwu, "/search.html?wd=Example", "/voddetail/42.html", "/vodwatch/42/ep3.html", false,
        """<div class="module-card-item-title"><a href="/voddetail/42.html"><strong>Example</strong></a></div>""",
        """<a class="module-play-list-link" href="/vodwatch/42/ep3.html">03</a>""")]
    [InlineData(PlaybackProvider.Haixing, "/s_all?ex=1&kw=Example", "/view/abc.html", "/play/abc-0-2.html", false,
        """<a href="/view/abc.html" title="Example">Example</a>""",
        """<a href="/play/abc-0-2.html" title="第3集" target="_self">第3集</a>""")]
    [InlineData(PlaybackProvider.Qisefan, "/vodsearch/-------------.html?wd=Example", "/voddetail/42.html", "/vodplay/42-2-3.html", false,
        """<a class="video-wrapper" href="/voddetail/42.html"><img class="videoimg" alt="Example" /></a>""",
        """<a href="/vodplay/42-2-3.html" title="第03集">第03集</a>""")]
    [InlineData(PlaybackProvider.Mutefun, "/index.php/ajax/suggest?mid=1&wd=Example", "/voddetail/42.html", "/vodplay/42-2-3.html", false,
        """{"list":[{"id":42,"name":"Example"}]}""",
        """<a class="module-play-list-link" href="/vodplay/42-2-3.html" title="播放 Example 第03集"><span>第03集</span></a>""")]
    [InlineData(PlaybackProvider.Dida, "/search/-------------.html?wd=Example&submit=", "/detail/42.html", "/play/42-2-3.html", false,
        """<a class="searchkey" href="/detail/42.html">Example</a>""",
        """<a class="btn btn-default" href="/play/42-2-3.html">第03集</a>""")]
    public async Task Website_Sources_Return_Numbered_Episodes_With_The_Correct_Playback_Mode(PlaybackProvider provider, string searchPath,
        string detailsPath, string episodePath, bool supportsNative, string searchHtml, string episodeHtml)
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
        Assert.Equal(supportsNative, episode.CanPlayInApp);
    }

    [Fact]
    public async Task WebsiteLookupTriesAnAliasAfterAFuzzyResultAndRemembersManualConfirmation()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var searches = 0;
        var http = new FakeHttpClientFactory()
            .OnRequest("wd=Example", _ =>
            {
                searches++;
                return """<a class="searchkey" href="/detail/41.html">Example sequel</a>""";
            })
            .On("wd=Alias", """<a class="searchkey" href="/detail/42.html">Alias</a>""")
            .On("/detail/42.html", """<a class="btn btn-default" href="/play/42-2-3.html">第03集</a>""");
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = (await catalog.GetSourcesAsync()).Single(item => item.Provider == PlaybackProvider.Dida);
        var first = Assert.Single(await catalog.SearchAsync([source], "Example", CancellationToken.None, ["Alias"], 73, true));
        Assert.Equal(3, Assert.Single(first.Episodes).Number);
        Assert.Same(first, Assert.Single(await catalog.SearchAsync([source], "Example", CancellationToken.None, ["Alias"], 73, true)));
        await catalog.RememberPlaylistAsync(73, source, first.LoadedPlaylist!, CancellationToken.None);
        var reopened = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var remembered = Assert.Single(await reopened.SearchAsync([source], "Example", CancellationToken.None, [], 73, true));
        Assert.Equal(first.LoadedPlaylist, remembered.LoadedPlaylist);
        Assert.Equal(1, searches);
    }

    [Fact]
    public async Task EmptyLookupExpiresAndRefreshBypassesItFromThePlaybackPanel()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var requests = 0;
        var clock = new LookupClock();
        var http = new FakeHttpClientFactory().OnRequest("empty.example", _ =>
        {
            requests++;
            return """{"episodes":[]}""";
        });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings), timeProvider: clock);
        await catalog.SaveCustomSourcesAsync([new("Empty", "https://empty.example/search?title={title}")]);
        var panel = new PlaybackViewModel(catalog, new FakeLauncher(), new FakeNativeLauncher(),
            new LocalizationService(settings), new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("Example", episodeCount: 1);
        panel.SourcePreference = panel.Sources.Single(source => source.Name == "Empty");

        await panel.FindCommand.ExecuteAsync(null);
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal(1, requests);
        await panel.RefreshEpisodesCommand.ExecuteAsync(null);
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal(2, requests);
        panel.SearchTitle = "Example 2";
        await panel.FindCommand.ExecuteAsync(null);
        clock.Now += TimeSpan.FromSeconds(44);
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal(3, requests);
        clock.Now += TimeSpan.FromSeconds(1);
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal(4, requests);
    }

    [Fact]
    public async Task FailedSearchIsNeverCachedAsAnEmptyLookup()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var requests = 0;
        var http = new FakeHttpClientFactory().OnResponse("empty.example", _ =>
        {
            requests++;
            return new HttpResponseMessage(requests == 1 ? HttpStatusCode.TooManyRequests : HttpStatusCode.OK)
            {
                Content = new StringContent("""{"episodes":[]}"""),
            };
        });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = new PlaybackSource("Empty", null, "https://empty.example/search?title={title}");

        Assert.True(Assert.Single(await catalog.SearchAsync([source], "Example", CancellationToken.None, reuseRecent: true)).Failed);
        Assert.False(Assert.Single(await catalog.SearchAsync([source], "Example", CancellationToken.None, reuseRecent: true)).Failed);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task UniqueMatchIsRememberedAcrossCatalogsAndAStaleIdFallsBackToTitle()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        const string title = "赛博朋克边缘行者2";
        var requested = new List<string>();
        var publishedId = 27226;
        var http = new FakeHttpClientFactory()
            .OnRequest("get_list", _ =>
            {
                requested.Add("search");
                return $$$"""{"info":{"rows":[{"vod_id":{{{publishedId}}},"vod_name":"赛博朋克：边缘行者 第二季"}]}}""";
            })
            .OnResponse("/GV27226/", _ =>
            {
                requested.Add("27226");
                return publishedId == 27226
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""<a href="/playGV27226-1-1/">01</a>""") }
                    : new HttpResponseMessage(HttpStatusCode.NotFound);
            })
            .OnRequest("/GV27227/", _ =>
            {
                requested.Add("27227");
                return """<a href="/playGV27227-1-1/">01</a>""";
            })
            .OnRequest("/GV27228/", _ =>
            {
                requested.Add("27228");
                return """<a href="/playGV27228-1-2/">02</a>""";
            });
        PlaybackCatalog NewCatalog() => new(http, settings, new SecureSettingsService(settings));
        var catalog = NewCatalog();
        var source = (await catalog.GetSourcesAsync()).Single(item => item.Provider == PlaybackProvider.Girigiri);

        Assert.Single(Assert.Single(await catalog.SearchAsync([source], title, CancellationToken.None, libraryId: 73)).Episodes);
        Assert.Equal(["search", "27226"], requested);
        requested.Clear();
        Assert.Single(Assert.Single(await NewCatalog().SearchAsync([source], title, CancellationToken.None, libraryId: 73)).Episodes);
        Assert.Equal(["27226"], requested);

        publishedId = 27227;
        requested.Clear();
        var recovered = Assert.Single(await NewCatalog().SearchAsync([source], title, CancellationToken.None, libraryId: 73));
        Assert.Equal("27227", recovered.LoadedPlaylist?.Id);
        Assert.Equal(["27226", "search", "27227"], requested);
        requested.Clear();
        Assert.Single(Assert.Single(await NewCatalog().SearchAsync([source], title, CancellationToken.None, libraryId: 73)).Episodes);
        Assert.Equal(["27227"], requested);

        requested.Clear();
        var ambiguous = Assert.Single(await NewCatalog().SearchAsync([source], "赛博朋克边缘行者", CancellationToken.None, libraryId: 73));
        Assert.Empty(ambiguous.Episodes);
        Assert.DoesNotContain("27227", requested);

        await catalog.RememberPlaylistAsync(73, source, new("27228", "Manual selection"), CancellationToken.None);
        requested.Clear();
        var manual = Assert.Single(await NewCatalog().SearchAsync([source], title, CancellationToken.None, libraryId: 73, forceRefresh: true));
        Assert.Equal(2, Assert.Single(manual.Episodes).Number);
        Assert.Equal(["27228"], requested);
    }

    [Fact]
    public async Task Episode_Detail_Budget_Includes_A_Stale_Remembered_Playlist()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var attempts = new List<string>();
        var stale = false;
        var http = new FakeHttpClientFactory()
            .OnRequest("get_list", _ => stale ? """
                {"info":{"rows":[{"vod_id":42,"vod_name":"Example 2"},
                                 {"vod_id":43,"vod_name":"Alternate Season 2"}]}}
                """ : """
                {"info":{"rows":[{"vod_id":41,"vod_name":"Example Season 2"},
                                 {"vod_id":42,"vod_name":"Example 2"},
                                 {"vod_id":43,"vod_name":"Alternate Season 2"}]}}
                """)
            .OnResponse("/GV41/", request =>
            {
                attempts.Add(request.RequestUri!.AbsolutePath);
                return stale ? new HttpResponseMessage(HttpStatusCode.NotFound) : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""<a href="/playGV41-1-1/">01</a>"""),
                };
            })
            .OnRequest("/GV42/", request =>
            {
                attempts.Add(request.RequestUri!.AbsolutePath);
                return "";
            })
            .OnRequest("/GV43/", _ => throw new InvalidOperationException("A third playlist was requested."));
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = (await catalog.GetSourcesAsync()).Single(item => item.Provider == PlaybackProvider.Girigiri);
        const string title = "Example Season 2";
        string[] aliases = ["Alternate Season 2"];
        Assert.Single(Assert.Single(await catalog.SearchAsync([source], title, CancellationToken.None, aliases, libraryId: 73)).Episodes);

        attempts.Clear();
        stale = true;
        var result = Assert.Single(await catalog.SearchAsync([source], title, CancellationToken.None, aliases, libraryId: 73));
        Assert.Empty(result.Episodes);
        Assert.False(result.Failed);
        Assert.Equal(["/GV41/", "/GV42/"], attempts);
    }

    private sealed class LookupClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 5, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task SavedEpisodePageOpensBeforeLookupAndFreshListReusesNoProviderRequests()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var clock = new LookupClock();
        var searches = 0;
        var details = 0;
        var requests = new FakeHttpClientFactory()
            .OnRequest("search_animes", _ =>
            {
                searches++;
                return """[{"id":25,"title":"Example Anime"}]""";
            })
            .OnRequest("get_anime_detail", _ =>
            {
                details++;
                return """{"sources":[{"name":"Main","episodes":[{"id":77,"kind":"main","episode_number":1}]}]}""";
            });
        PlaybackCatalog NewCatalog() => new(requests, settings, new SecureSettingsService(settings), timeProvider: clock);
        var catalog = NewCatalog();
        var source = (await catalog.GetSourcesAsync()).Single(item => item.Provider == PlaybackProvider.Xifan);
        await catalog.SaveBuiltInSourceAsync(source.NameKey!, new(IsPreset: true, AutoLoadEpisodes: true));
        var browser = new FakeLauncher();
        var loc = new LocalizationService(settings);
        PlaybackViewModel NewPanel() => new(NewCatalog(), browser, new FakeNativeLauncher(), loc,
            new EmptyCache(), new SeasonDownloadLauncher());
        var panel = NewPanel();
        await panel.LoadAsync("Example Anime", episodeCount: 1, mediaId: 73);
        await panel.LoadPresetEpisodesCommand.ExecuteAsync(null);
        Assert.Equal(0, searches + details);
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal(1, searches);
        Assert.Equal(1, details);

        panel = NewPanel();
        await panel.LoadAsync("Example Anime", episodeCount: 1, mediaId: 73);
        await panel.OpenEpisodeWebsiteCommand.ExecuteAsync(Assert.Single(panel.EpisodeChoices));
        Assert.Equal("/anime/25/play/77", browser.Opened?.AbsolutePath);
        Assert.False(panel.CanPlayListedEpisodes);
        await panel.FindCommand.ExecuteAsync(null);
        Assert.True(panel.CanPlayListedEpisodes);
        Assert.Equal(1, details);
        await panel.RefreshEpisodesCommand.ExecuteAsync(null);
        Assert.Equal(2, details);

        clock.Now = clock.Now.AddMinutes(31);
        panel = NewPanel();
        await panel.LoadAsync("Example Anime", episodeCount: 1, mediaId: 73);
        await panel.LoadPresetEpisodesCommand.ExecuteAsync(null);
        Assert.False(panel.CanPlayListedEpisodes);
        Assert.Equal(2, details);
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal(1, searches);
        Assert.Equal(3, details);
    }

    [Fact]
    public async Task SubscriptionImportsOnlyExplicitBrowserSearchTemplates()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new FakeHttpClientFactory().On("css1.json", """
            {"schemaVersion":2,"mediaSources":[
              {"factoryId":"web-selector","arguments":{"name":"Example","searchConfig":{"searchUrl":"https://media.example/?q={keyword}","matchVideo":"ignored"}}},
              {"factoryId":"web-selector","arguments":{"name":"Unsafe","searchConfig":{"searchUrl":"https://{keyword}.example/"}}},
              {"factoryId":"json-api","arguments":{"name":"Unsupported","searchConfig":{"searchUrl":"https://media.example/?q={keyword}"}}}
            ]}
            """);
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = Assert.Single(await catalog.LoadSubscriptionAsync("css1", CancellationToken.None));
        Assert.Equal(new CustomPlaybackSource("Example", "https://media.example/?q={title}", true), source);
        Assert.Empty(await catalog.GetCustomSourcesAsync());
        await settings.SetAsync(SettingKeys.OnlineWatchEnabled, "false");
        Assert.Empty(await catalog.LoadSubscriptionAsync("css1", CancellationToken.None));
    }

    [Theory]
    [InlineData(0, "https://cdn.example.com/video.m3u8", true)]
    [InlineData(0, "https://example.com/external-player?url=video.m3u8", false)]
    [InlineData(0, "http://cdn.example.com/video.mp4", false)]
    [InlineData(2, "https://cdn.example.com/video.m3u8", false)]
    public async Task Website_Native_Lines_Only_Resolve_Plain_Https_Media(int encoding, string media, bool expected)
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        const string page = "https://m.fcdm.org.cn/v/42-1-3/";
        var html = $$"""<script>var player_aaaa={"encrypt":{{encoding}},"url":"{{media}}"};</script>""";
        var http = new FakeHttpClientFactory().OnContent(page, html, "text/html");
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));

        var candidate = new PlaybackStream(new Uri(page), "1", PlaybackProvider.Fengche);
        var resolved = await catalog.ResolveStreamAsync(candidate, CancellationToken.None);
        Assert.Equal(expected ? media : null, resolved?.AbsoluteUri);
        Assert.Null(await catalog.ResolveStreamAsync(candidate with { Url = new Uri("https://m.fcdm.org.cn/v/42-1-3/?other=1") },
            CancellationToken.None));
    }

    [Fact]
    public async Task Sakura_One_Resolves_Video_From_Its_Public_Episode_Feed()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new FakeHttpClientFactory().On("/_get_plays/42/ep3", """
            {"video_plays":[
              {"play_data":"https://example.org/player"},
              {"play_data":"https://cdn.example.org/broken.m3u8"},
              {"play_data":"https://cdn.example.org/episode.m3u8"}
            ]}
            """).OnContent("episode.m3u8", "#EXTM3U\n#EXT-X-ENDLIST", "application/vnd.apple.mpegurl");
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var stream = new PlaybackStream(new Uri("https://yhdm.one/vod-play/42/ep3.html"), Provider: PlaybackProvider.SakuraOne);

        Assert.Equal("https://cdn.example.org/episode.m3u8", (await catalog.ResolveStreamAsync(stream, CancellationToken.None))?.AbsoluteUri);
        await settings.SetAsync(SettingKeys.OnlineWatchEnabled, "false");
        Assert.Null(await catalog.ResolveStreamAsync(stream, CancellationToken.None));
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
    public async Task Local_Episode_And_Website_Require_An_Explicit_Lookup_Without_Extra_Requests()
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
        var loc = new LocalizationService(settings);
        var panel = new PlaybackViewModel(catalog, browser, native, loc,
            new EmptyCache(), new SeasonDownloadLauncher());

        await panel.LoadAsync("Example Anime", episodeCount: 1);
        var localChoice = Assert.Single(panel.EpisodeChoices);
        Assert.Null(localChoice.Episode);
        Assert.Equal(0, searches);

        await panel.OpenChoiceCommand.ExecuteAsync(localChoice);
        Assert.Equal(loc.Text("Playback.FindRequired"), panel.ToastMessage);
        await panel.OpenEpisodeWebsiteCommand.ExecuteAsync(localChoice);
        Assert.Equal(loc.Text("Playback.EpisodeWebsiteNeedsLookup"), panel.ToastMessage);
        Assert.Equal(0, searches);
        Assert.Null(native.Queue);
        Assert.Null(browser.Opened);
        Assert.False(panel.CanPlayListedEpisodes);

        await panel.FindCommand.ExecuteAsync(null);
        Assert.True(panel.CanPlayListedEpisodes);
        await panel.FindCommand.ExecuteAsync(null);
        await panel.OpenChoiceCommand.ExecuteAsync(Assert.Single(panel.EpisodeChoices));
        Assert.Equal(1, searches);
        Assert.Equal("Beginning", Assert.Single(panel.EpisodeChoices).Title);
        var lines = Assert.Single(native.Queue!.Entries).Lines;
        Assert.Equal(["Main", "Alternate"], lines.Select(line => line.ChoiceLabel));
        Assert.Equal("/alternate.m3u8", (await catalog.ResolveStreamAsync(lines[1].Stream, CancellationToken.None))!.AbsolutePath);
        Assert.Null(browser.Opened);

        panel.SourcePreference = panel.Sources.Single(source => source.Provider == PlaybackProvider.Girigiri);
        Assert.False(panel.CanPlayListedEpisodes);
        await panel.OpenChoiceCommand.ExecuteAsync(localChoice);
        Assert.Equal(loc.Text("Playback.FindRequired"), panel.ToastMessage);

        await settings.SetAsync(SettingKeys.OnlineWatchEnabled, "false");
        Assert.Null(await catalog.ResolveStreamAsync(lines[1].Stream, CancellationToken.None));
    }

    [Fact]
    public async Task XifanTicketRateLimitIsSharedAcrossEpisodesWhileMetadataRemainsAvailable()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var tickets = 0;
        var http = new FakeHttpClientFactory()
            .OnResponse("issue-web-playback", _ =>
            {
                tickets++;
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
                return response;
            })
            .On("search_animes", """[{"id":25,"title":"Example"}]""")
            .On("get_anime_detail", """
                {"sources":[{"name":"Main","episodes":[{"id":77,"kind":"main","episode_number":1}]}]}
                """);
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = (await catalog.GetSourcesAsync()).Single(item => item.Provider == PlaybackProvider.Xifan);
        var stream = new PlaybackStream(new Uri("https://next.xifanacg.com/anime/25/play/77"), "Main", PlaybackProvider.Xifan, 77);

        var first = await Assert.ThrowsAsync<PlaybackRateLimitedException>(
            () => catalog.ResolveStreamAsync(stream, CancellationToken.None));
        Assert.InRange(first.RetryAt, DateTimeOffset.UtcNow.AddSeconds(5), DateTimeOffset.UtcNow.AddSeconds(7));
        var second = await Assert.ThrowsAsync<PlaybackRateLimitedException>(
            () => catalog.ResolveStreamAsync(stream with { ProviderEpisodeId = 78 }, CancellationToken.None));
        Assert.Equal(first.RetryAt, second.RetryAt);
        Assert.Equal(1, tickets);
        var result = Assert.Single(await catalog.SearchAsync([source], "Example", CancellationToken.None));
        Assert.Single(result.Episodes);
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
            new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("Library title", 1, [new Episode { EpisodeNumber = 1, Title = "A named first episode" }],
            ["Alternate name"]);
        panel.SourcePreference = panel.Sources.Single(source => source.Provider == PlaybackProvider.Girigiri);
        await panel.FindCommand.ExecuteAsync(null);
        await panel.OpenChoiceCommand.ExecuteAsync(Assert.Single(panel.EpisodeChoices));
        Assert.Equal("A named first episode", Assert.Single(native.Queue!.Entries).DisplayTitle);
        panel.SelectedSource = panel.Sources.Single(item => item.Provider == PlaybackProvider.Xifan);
        Assert.Empty(panel.Episodes);
        Assert.True(panel.ShowSelectHint);
    }

    [Fact]
    public async Task Girigiri_Retries_Traditional_And_Saved_Japanese_Titles()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var queries = new List<string>();
        const string title = "赛博朋克：边缘行者2";
        const string traditional = "賽博朋克：邊緣行者2";
        const string japanese = "サイバーパンク：エッジランナーズ2";
        var http = new FakeHttpClientFactory()
            .OnRequest("get_list", request =>
            {
                var term = Uri.UnescapeDataString(request.RequestUri!.Query.Split("vod_name=")[1]);
                queries.Add(term);
                return term == japanese
                    ? """{"info":{"rows":[{"vod_id":42,"vod_name":"サイバーパンク：エッジランナーズ2"}]}}"""
                    : """{"info":{"rows":[{"vod_id":41,"vod_name":"賽博朋克：邊緣行者"}]}}""";
            })
            .On("/GV42/", """<a href="/playGV42-1-1/">01</a>""");
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = (await catalog.GetSourcesAsync()).Single(source => source.Provider == PlaybackProvider.Girigiri);

        var result = Assert.Single(await catalog.SearchAsync([source], title, CancellationToken.None, [japanese]));

        Assert.Equal(["赛博", title, traditional, japanese], queries);
        Assert.Equal("42", result.LoadedPlaylist?.Id);
        Assert.Single(result.Episodes);
        Assert.Equal("42", Assert.Single(PlaybackTitleSearch.RankMatches(title, [],
            [new("41", "賽博朋克：邊緣行者"), new("42", traditional)])).Playlist.Id);
    }

    [Fact]
    public async Task Girigiri_Loads_The_Primary_Season_Title_Before_Matching_Aliases()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var details = new List<string>();
        var http = new FakeHttpClientFactory()
            .On("get_list", """
                {"info":{"rows":[{"vod_id":41,"vod_name":"赛博朋克：边缘行者"},
                                 {"vod_id":43,"vod_name":"Cyberpunk: Edgerunners 2"},
                                 {"vod_id":42,"vod_name":"赛博朋克：边缘行者第二季"}]}}
                """)
            .OnRequest("/GV42/", request =>
            {
                details.Add(request.RequestUri!.AbsolutePath);
                return """<a href="/playGV42-1-1/">01</a>""";
            })
            .OnRequest("/GV43/", request =>
            {
                details.Add(request.RequestUri!.AbsolutePath);
                return """<a href="/playGV43-1-1/">01</a>""";
            });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = (await catalog.GetSourcesAsync()).Single(source => source.Provider == PlaybackProvider.Girigiri);

        var result = Assert.Single(await catalog.SearchAsync([source], "赛博朋克：边缘行者第二季",
            CancellationToken.None, ["Cyberpunk: Edgerunners 2", "赛博朋克：边缘行者"]));

        Assert.Equal("42", result.LoadedPlaylist?.Id);
        Assert.Equal(1, Assert.Single(result.Episodes).Number);
        Assert.Equal(["/GV42/"], details);
    }

    [Fact]
    public async Task Girigiri_Only_Tries_A_Same_Season_Alias_If_The_Requested_Episode_Is_Missing()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var details = new List<string>();
        var http = new FakeHttpClientFactory()
            .On("get_list", """
                {"info":{"rows":[{"vod_id":41,"vod_name":"Cyberpunk: Edgerunners"},
                                 {"vod_id":42,"vod_name":"赛博朋克：边缘行者第二季"},
                                 {"vod_id":43,"vod_name":"Cyberpunk: Edgerunners 2"}]}}
                """)
            .OnRequest("/GV", request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                details.Add(path);
                return path switch
                {
                    "/GV42/" => """<a href="/playGV42-1-1/">01</a>""",
                    "/GV43/" => """<a href="/playGV43-1-2/">02</a>""",
                    _ => throw new InvalidOperationException("The first season is not a candidate."),
                };
            });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = (await catalog.GetSourcesAsync()).Single(source => source.Provider == PlaybackProvider.Girigiri);

        var result = Assert.Single(await catalog.SearchAsync([source], "赛博朋克：边缘行者第二季",
            CancellationToken.None, ["Cyberpunk: Edgerunners", "Cyberpunk: Edgerunners 2"], requiredEpisode: 2));

        Assert.Equal("43", result.LoadedPlaylist?.Id);
        Assert.Equal(2, Assert.Single(result.Episodes).Number);
        Assert.Equal(["/GV42/", "/GV43/"], details);
    }

    [Theory]
    [InlineData("赛博朋克边缘行者2", "赛博朋克：边缘行者")]
    [InlineData("赛博朋克：边缘行者 2", "Cyberpunk: Edgerunners 2")]
    [InlineData("赛博朋克：边缘行者第二季", "赛博朋克：边缘行者")]
    [InlineData("Cyberpunk: Edgerunners 2", "賽博朋克：邊緣行者 第二季")]
    public async Task Girigiri_Cyberpunk_Finds_Season_Two_In_One_Search(string title, string alias)
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var requests = new List<string>();
        var http = new FakeHttpClientFactory()
            .OnRequest("get_list", request =>
            {
                var term = Uri.UnescapeDataString(request.RequestUri!.Query.Split("vod_name=")[1]);
                requests.Add(term);
                return term == "赛博"
                    ? """
                        {"info":{"rows":[{"vod_id":788,"vod_name":"赛博朋克：边缘行者"},
                                          {"vod_id":27226,"vod_name":"赛博朋克：边缘行者 第二季"}]}}
                        """
                    : """{"info":{"rows":[]}}""";
            })
            .OnRequest("/GV27226/", _ =>
            {
                requests.Add("/GV27226/");
                return string.Concat(Enumerable.Range(1, 2).SelectMany(line =>
                    Enumerable.Range(1, 10).Select(number => $"""<a class="hide this-link" href="/playGV27226-{line}-{number}/">{number:00}</a>""")));
            });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var source = (await catalog.GetSourcesAsync()).Single(source => source.Provider == PlaybackProvider.Girigiri);

        var result = Assert.Single(await catalog.SearchAsync([source], title, CancellationToken.None, [alias]));

        Assert.Equal(["赛博", "/GV27226/"], requests);
        Assert.Equal("27226", result.LoadedPlaylist?.Id);
        Assert.Equal(10, result.Episodes.Count);
        Assert.All(result.Episodes, episode => Assert.Equal(2, episode.NativeStreams.Count));
    }

    [Fact]
    public async Task Auto_Match_Stops_Before_Requesting_The_Next_Preset_On_Success()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var hosts = new List<string>();
        var http = new FakeHttpClientFactory().OnRequest(".fixture.example", request =>
        {
            hosts.Add(request.RequestUri!.Host);
            return """{"episodes":[{"title":"First","number":1,"url":"https://cdn.example/first.mp4"}]}""";
        });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        await catalog.SaveCustomSourcesAsync([
            new("First", "https://first.fixture.example/find?title={title}", IsPreset: true),
            new("Second", "https://second.fixture.example/find?title={title}", IsPreset: true)
        ]);
        var panel = new PlaybackViewModel(catalog, new FakeLauncher(), new FakeNativeLauncher(),
            new LocalizationService(settings), new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("Example", episodeCount: 1);

        await panel.FindCommand.ExecuteAsync(null);

        Assert.Equal(["first.fixture.example"], hosts);
        Assert.Equal("First", panel.SelectedSource!.Name);
        Assert.True(panel.CanPlayListedEpisodes);
    }

    [Fact]
    public async Task AutoMatchChecksAtMostTwoPresetsAndTheNextOneIsStillSelectable()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var hosts = new List<string>();
        var http = new FakeHttpClientFactory().OnRequest(".fixture.example", request =>
        {
            hosts.Add(request.RequestUri!.Host);
            return """{"episodes":[]}""";
        });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        await catalog.SaveCustomSourcesAsync([
            new("First", "https://first.fixture.example/?title={title}", IsPreset: true),
            new("Second", "https://second.fixture.example/?title={title}", IsPreset: true),
            new("Third", "https://third.fixture.example/?title={title}", IsPreset: true)
        ]);
        var panel = new PlaybackViewModel(catalog, new FakeLauncher(), new FakeNativeLauncher(),
            new LocalizationService(settings), new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("Example", episodeCount: 1);

        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal(["first.fixture.example", "second.fixture.example"], hosts);

        panel.SourcePreference = panel.Sources.Single(source => source.Name == "Third");
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal("third.fixture.example", hosts[2]);
        Assert.Equal(3, hosts.Count);
    }

    [Fact]
    public async Task Episode_Website_Shortcut_Uses_The_Selected_Source_Without_Resolving_A_Stream()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var requests = new List<string>();
        var http = new FakeHttpClientFactory().OnRequest("chosen.example", request =>
        {
            requests.Add(request.RequestUri!.AbsolutePath);
            return """
                {"episodes":[{"title":"First","number":1,"url":"https://chosen.example/watch/first"},
                             {"title":"Second","number":2,"url":"https://chosen.example/watch/second",
                              "streams":[{"url":"https://cdn.example/second.mp4"}]}]}
                """;
        });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        await catalog.SaveCustomSourcesAsync([new("Chosen", "https://chosen.example/find?title={title}")]);
        var browser = new FakeLauncher();
        var native = new FakeNativeLauncher();
        var panel = new PlaybackViewModel(catalog, browser, native, new LocalizationService(settings),
            new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("Example", episodeCount: 2);
        panel.SourcePreference = panel.Sources.Single(source => source.Name == "Chosen");

        await panel.FindCommand.ExecuteAsync(null);
        await panel.OpenEpisodeWebsiteCommand.ExecuteAsync(panel.EpisodeChoices[1]);

        Assert.Equal(new Uri("https://chosen.example/watch/second"), browser.Opened);
        Assert.Equal(["/find"], requests);
        Assert.Null(native.OpenedEpisode);
    }

    [Theory]
    [InlineData("https://cdn.example/stream.m3u8")]
    [InlineData("https://cdn.example/stream")]
    public async Task Episode_Website_Shortcut_Does_Not_Open_A_Media_Stream(string stream)
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var http = new FakeHttpClientFactory().On("feed.example",
            $$"""{"episodes":[{"title":"First","number":1,"streams":[{"url":"{{stream}}"}]}]}""");
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        await catalog.SaveCustomSourcesAsync([new("Feed", "https://feed.example/find?title={title}")]);
        var browser = new FakeLauncher();
        var native = new FakeNativeLauncher();
        var loc = new LocalizationService(settings);
        var panel = new PlaybackViewModel(catalog, browser, native, loc, new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("Example", episodeCount: 1);
        panel.SourcePreference = panel.Sources.Single(source => source.Name == "Feed");

        await panel.FindCommand.ExecuteAsync(null);
        await panel.OpenEpisodeWebsiteCommand.ExecuteAsync(Assert.Single(panel.EpisodeChoices));

        Assert.Null(browser.Opened);
        Assert.Null(native.OpenedEpisode);
        Assert.Equal(loc.Text("Playback.EpisodeWebsiteUnavailable"), panel.ToastMessage);
    }

    [Fact]
    public async Task Explicit_Source_Lookup_Leaves_Other_Sources_For_The_Player()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var requested = new List<string>();
        var http = new FakeHttpClientFactory().OnRequest(".fixture.example", request =>
        {
            var host = request.RequestUri!.Host;
            requested.Add(host);
            return $$"""{"episodes":[{"title":"First","number":1,"url":"https://{{host}}/episode.mp4"}]}""";
        });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        await catalog.SaveCustomSourcesAsync([
            new("Chosen", "https://chosen.fixture.example/find?title={title}"),
            new("Alternate", "https://alternate.fixture.example/find?title={title}", IsPreset: true),
        ]);
        var native = new FakeNativeLauncher();
        var panel = new PlaybackViewModel(catalog, new FakeLauncher(), native, new LocalizationService(settings),
            new EmptyCache(), new SeasonDownloadLauncher());
        await panel.LoadAsync("Example", episodeCount: 1);
        panel.SourcePreference = panel.Sources.Single(source => source.Name == "Chosen");
        await panel.FindCommand.ExecuteAsync(null);
        await panel.OpenChoiceCommand.ExecuteAsync(Assert.Single(panel.EpisodeChoices));

        Assert.Equal(["chosen.fixture.example"], requested);
        var queue = Assert.IsType<NativePlaybackQueue>(native.Queue);
        var entry = Assert.Single(queue.Entries);
        var pending = Assert.Single(entry.Presets, preset => preset.SourceName == "Alternate");
        Assert.Equal(PlaybackPresetState.NotLoaded, pending.State);
        var source = Assert.IsType<PlaybackSource>(pending.Source);
        var alternate = Assert.Single(await catalog.SearchAsync([source], queue.Title, CancellationToken.None));
        var updated = NativePlaybackQueues.WithLoadedSources(queue, entry,
            new Dictionary<PlaybackSource, PlaybackResult> { [source] = alternate });
        Assert.Equal(["chosen.fixture.example", "alternate.fixture.example"], requested);
        Assert.Equal(["Chosen", "Alternate"], updated.Lines.Select(line => line.SourceName));
    }

    [Fact]
    public async Task Lookup_Limits_Total_Concurrency_Without_Using_A_Slot_For_A_Busy_Source()
    {
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var anotherSourceStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var active = new Dictionary<string, int>();
        var maxTotal = 0;
        var maxPerSource = 0;
        var http = new CallbackHttp(async (request, token) =>
        {
            var host = request.RequestUri!.Host;
            lock (active)
            {
                active[host] = active.GetValueOrDefault(host) + 1;
                maxTotal = Math.Max(maxTotal, active.Values.Sum());
                maxPerSource = Math.Max(maxPerSource, active[host]);
            }
            (host == "one.example" ? firstStarted : anotherSourceStarted).TrySetResult();
            await release.Task.WaitAsync(token);
            lock (active)
            {
                active[host]--;
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"episodes":[]}""") };
        });
        var settings = new ImmediatePlaybackSettings();
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        PlaybackSource Source(string host) => new(host, null, $"https://{host}/search?q={{title}}");
        var first = catalog.SearchAsync([Source("one.example")], "First", CancellationToken.None);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var sameSource = catalog.SearchAsync([Source("one.example")], "Second", CancellationToken.None);
        var otherSources = catalog.SearchAsync([Source("two.example"), Source("three.example")], "Third", CancellationToken.None);
        try
        {
            await anotherSourceStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        }
        finally
        {
            release.TrySetResult();
            await Task.WhenAll(first, sameSource, otherSources);
        }
        Assert.Equal(2, maxTotal);
        Assert.Equal(1, maxPerSource);
    }

    [Fact]
    public async Task Resolve_Shares_The_Episode_Page_Between_Playback_And_Quality_Probing()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        var http = new CallbackHttp(async (request, token) =>
        {
            Interlocked.Increment(ref requests);
            started.TrySetResult();
            await release.Task.WaitAsync(token);
            var line = request.RequestUri!.AbsolutePath.Contains("-2-", StringComparison.Ordinal) ? "alternate" : "main";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""
                    <script>var player_aaaa={"encrypt":0,"url":"https://cdn.example/{{line}}.m3u8"}</script>
                    """),
            };
        });
        var settings = new ImmediatePlaybackSettings();
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var episode = new PlaybackStream(new Uri("https://bg.girigirilove.com/playGV42-1-1/"),
            "Original label", PlaybackProvider.Girigiri);

        var player = catalog.ResolveStreamAsync(episode, CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var probe = catalog.ResolveStreamAsync(episode with { Height = 1080, Name = "Display label" },
            CancellationToken.None, qualityProbe: true);
        var download = catalog.ResolveStreamAsync(episode with { Height = 720 }, CancellationToken.None);
        release.TrySetResult();
        Assert.Equal(new Uri("https://cdn.example/main.m3u8"), await player);
        Assert.Equal(await player, await probe);
        Assert.Equal(await player, await download);
        Assert.Equal(1, requests);

        var otherLine = episode with { Url = new Uri("https://bg.girigirilove.com/playGV42-2-1/") };
        Assert.Equal(new Uri("https://cdn.example/alternate.m3u8"),
            await catalog.ResolveStreamAsync(otherLine, CancellationToken.None));
        Assert.Equal(2, requests);
    }

    private sealed class CallbackHttp(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(respond));

        private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => respond(request, cancellationToken);
        }
    }

    private sealed class ImmediatePlaybackSettings : ISettingsService
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
            => Task.FromResult<string?>(null);
        public Task<string> GetAsync(string key, string defaultValue, CancellationToken cancellationToken = default)
            => Task.FromResult(defaultValue);
        public Task<bool> GetBoolAsync(string key, bool defaultValue, CancellationToken cancellationToken = default)
            => Task.FromResult(defaultValue);
        public Task SetAsync(string key, string? value, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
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
            IProgress<PlaybackCacheProgress> progress, CancellationToken cancellationToken, int? height = null,
            bool createArchive = false) => throw new NotSupportedException();
    }

    private sealed class TestDownloadLauncher(string pickedFolder) : ISeasonDownloadLauncher
    {
        public void Open(PlaybackViewModel model) { }
        public void Close(PlaybackViewModel model) { }
        public string? PickFolder(string title, string? initialDirectory) => pickedFolder;
    }
}
