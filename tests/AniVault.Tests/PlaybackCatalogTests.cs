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
        var panel = new PlaybackViewModel(catalog, launcher, new LocalizationService(settings));

        await panel.LoadAsync("A & B");
        Assert.Empty(panel.Episodes);
        await panel.FindCommand.ExecuteAsync(null);
        Assert.Equal("First", panel.SelectedSource!.Name);
        Assert.Equal([1, 2], panel.Episodes.Select(e => e.Number!.Value));

        panel.SelectedSource = panel.Sources.Single(s => s.Name == "Second");
        var alternate = Assert.Single(panel.Episodes);
        await panel.OpenEpisodeCommand.ExecuteAsync(alternate);
        Assert.Equal("second.example", launcher.Opened!.Host);
        panel.SelectedSource = panel.Sources[0];
        Assert.Empty(panel.Episodes);
        Assert.NotNull(panel.Message);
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

    private sealed class FakeLauncher : IPlaybackLauncher
    {
        public Uri? Opened { get; private set; }
        public Task<bool> OpenAsync(Uri url)
        {
            Opened = url;
            return Task.FromResult(true);
        }
    }
}
