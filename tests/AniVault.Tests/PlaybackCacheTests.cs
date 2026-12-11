using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using AniVault.Metadata;
using AniVault.Models;
using AniVault.Playback;
using AniVault.Services;

namespace AniVault.Tests;

public sealed class PlaybackCacheTests
{
    [Fact]
    public async Task SingleEpisodeDownloadsOnlyTheRequestedSlotAndReportsTransferProgress()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        var fetched = new List<string>();
        var http = new FakeHttpClientFactory()
            .OnResponse("first.mp4", _ =>
            {
                fetched.Add("first");
                return new(HttpStatusCode.OK) { Content = new StringContent("first video", null, "video/mp4") };
            })
            .OnResponse("next.mp4", _ =>
            {
                fetched.Add("next");
                return new(HttpStatusCode.OK) { Content = new StringContent("next video", null, "video/mp4") };
            });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var cache = new PlaybackCache(library.Paths, catalog, http);
        var episodes = new NativePlaybackQueue("Sample", [Entry(1, "first.mp4"), Entry(2, "next.mp4")]);
        var observations = new List<PlaybackCacheProgress>();
        var result = await cache.DownloadAsync(22, library.DataDirectory, episodes with { DownloadEntryIndex = 1 },
            new InlineProgress(observations.Add), CancellationToken.None, createArchive: true);

        Assert.Equal(["next"], fetched);
        Assert.Equal(new PlaybackCacheResult(1, 0, 0), result);
        Assert.Contains(observations, state => state.Total == 1 && state.EpisodeFraction == 1 && state.BytesReceived == 10);
        Assert.Equal(2, Assert.Single((await cache.LoadAsync(22)).Episodes).Number);
        await cache.DownloadAsync(22, library.DataDirectory, episodes with { DownloadEntryIndex = 0 },
            new InlineProgress(), CancellationToken.None);
        Assert.Equal([1, 2], (await cache.LoadAsync(22)).Episodes.Select(episode => episode.Number!.Value));
    }

    [Fact]
    public async Task Download_Pauses_At_Rate_Limit_And_Preserves_Completed_Episodes()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        var requests = new List<string>();
        var http = new FakeHttpClientFactory()
            .OnResponse("first.mp4", _ =>
            {
                requests.Add("first");
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("video", null, "video/mp4") };
            })
            .OnResponse("limited.mp4", _ =>
            {
                requests.Add("limited");
                throw new ProviderAccessException(HttpStatusCode.TooManyRequests, DateTimeOffset.UtcNow.AddSeconds(30));
            })
            .OnRequest("third.mp4", _ => { requests.Add("third"); return "video"; });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var cache = new PlaybackCache(library.Paths, catalog, http);
        var queue = new NativePlaybackQueue("Sample", [Entry(1, "first.mp4"), Entry(2, "limited.mp4"), Entry(3, "third.mp4")]);
        var outcome = await cache.DownloadAsync(1, library.DataDirectory, queue, new InlineProgress(), CancellationToken.None);

        Assert.Equal(HttpStatusCode.TooManyRequests, outcome.PausedBy?.StatusCode);
        Assert.Equal(1, outcome.Saved);
        Assert.Equal(["first", "limited"], requests);
        Assert.Equal(1, Assert.Single((await cache.LoadAsync(1)).Episodes).Number);
    }

    [Fact]
    public async Task Downloads_Direct_And_Hls_Episodes_And_Reopens_Them_Offline()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        var http = new FakeHttpClientFactory()
            .On("unavailable.mp4", "", HttpStatusCode.Forbidden)
            .OnContent("direct.mp4", "mp4 data", "video/mp4")
            .OnContent("master.m3u8", """
                #EXTM3U
                #EXT-X-STREAM-INF:BANDWIDTH=800000
                content/selected.m3u8
                """, "application/vnd.apple.mpegurl")
            .OnContent("selected.m3u8", """
                #EXTM3U
                #EXT-X-VERSION:7
                #EXT-X-TARGETDURATION:6
                #EXT-X-MAP:URI="header.mp4"
                #EXTINF:5.5,
                clip.m4s?token=short-lived
                #EXT-X-ENDLIST
                """, "application/vnd.apple.mpegurl")
            .OnContent("/content/header.mp4", "initialization", "video/mp4")
            .OnContent("/content/clip.m4s", "segment data", "video/iso.segment");
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var service = new PlaybackCache(library.Paths, catalog, http);
        var queue = new NativePlaybackQueue("A / B", [Entry(1, "unavailable.mp4", "direct.mp4"), Entry(2, "master.m3u8")]);
        var progress = new InlineProgress();
        var destination = Path.Combine(library.Paths.DataDirectory!, "Downloads");

        var result = await service.DownloadAsync(42, destination, queue, progress, CancellationToken.None);
        Assert.Equal(new PlaybackCacheResult(2, 0, 0), result);
        Assert.Equal(2, progress.Last!.Finished);
        Assert.Equal(new PlaybackCacheResult(0, 2, 0),
            await service.DownloadAsync(42, destination, queue, progress, CancellationToken.None));
        var packaged = await service.DownloadAsync(42, destination, queue, progress, CancellationToken.None,
            createArchive: true);
        Assert.NotNull(packaged.ArchivePath);
        Assert.Equal(destination, Path.GetDirectoryName(packaged.ArchivePath));
        using (var archive = ZipFile.OpenRead(packaged.ArchivePath))
        {
            Assert.NotNull(archive.GetEntry("episode-n000001/video.mp4"));
            Assert.NotNull(archive.GetEntry("episode-n000002/video.m3u8"));
            Assert.NotNull(archive.GetEntry("episode-n000002/segment-00001.m4s"));
        }

        await settings.SetAsync(SettingKeys.OnlineWatchEnabled, "false");
        var offline = await new PlaybackCache(library.Paths, catalog, http).LoadAsync(42);
        Assert.Equal([1, 2], offline.Episodes.Select(episode => episode.Number!.Value));
        var playlist = await File.ReadAllTextAsync(offline.Episodes[1].Path);
        Assert.DoesNotContain("https:", playlist);
        Assert.DoesNotContain("token=", playlist);
        Assert.Contains("init-00000.mp4", playlist);
        Assert.Contains("segment-00001.m4s", playlist);
        var playback = NativePlaybackQueues.FromOffline("A / B", "Offline", offline.Episodes);
        Assert.True(playback.IsOffline);
        Assert.All(playback.Entries, entry => Assert.True(Assert.Single(entry.Lines).Stream.Url.IsFile));
    }

    [Fact]
    public async Task Selected_Height_Uses_The_Matching_Variant_And_Skips_Unknown_Quality()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        var http = new FakeHttpClientFactory()
            .OnContent("master.m3u8", """
                #EXTM3U
                #EXT-X-STREAM-INF:BANDWIDTH=1400000,RESOLUTION=1920x1080
                high.m3u8
                #EXT-X-STREAM-INF:BANDWIDTH=800000,RESOLUTION=1280x720
                medium.m3u8
                """, "application/vnd.apple.mpegurl")
            .OnContent("medium.m3u8", """
                #EXTM3U
                #EXT-X-TARGETDURATION:5
                #EXTINF:5,
                medium.ts
                #EXT-X-ENDLIST
                """, "application/vnd.apple.mpegurl")
            .OnContent("medium.ts", "720p segment", "video/mp2t");
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var cache = new PlaybackCache(library.Paths, catalog, http);
        var queue = new NativePlaybackQueue("Example", [Entry(1, "master.m3u8"), Entry(2, "unknown.mp4")]);

        Assert.Equal([1080, 720], await cache.ProbeQualitiesAsync(queue, CancellationToken.None));
        var outcome = await cache.DownloadAsync(1, library.Paths.DataDirectory!, queue, new InlineProgress(), CancellationToken.None, 720);
        Assert.Equal(new PlaybackCacheResult(1, 0, 1), outcome);
        var offline = await cache.LoadAsync(1);
        var episode = Assert.Single(offline.Episodes);
        Assert.Equal(720, episode.Height);
        Assert.EndsWith("-720p", offline.Folder);
        Assert.Equal("720p segment", await File.ReadAllTextAsync(Path.Combine(Path.GetDirectoryName(episode.Path)!, "segment-00000.ts")));

        var unavailable = await cache.DownloadAsync(1, library.Paths.DataDirectory!, queue, new InlineProgress(), CancellationToken.None, 480);
        Assert.Equal(2, unavailable.Unavailable);
        Assert.Equal(offline.Folder, (await cache.LoadAsync(1)).Folder);
    }

    [Fact]
    public async Task Cancellation_Leaves_Completed_Episodes_And_Encrypted_Hls_Is_Not_Cached()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        var http = new FakeHttpClientFactory()
            .OnContent("direct.mp4", "mp4 data", "video/mp4")
            .OnContent("encrypted.m3u8", """
                #EXTM3U
                #EXT-X-TARGETDURATION:5
                #EXT-X-KEY:METHOD=SAMPLE-AES,URI="enc.key"
                #EXTINF:5,
                segment.ts
                #EXT-X-ENDLIST
                """, "application/vnd.apple.mpegurl");
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var service = new PlaybackCache(library.Paths, catalog, http);
        var queue = new NativePlaybackQueue("Example", [Entry(1, "direct.mp4"), Entry(2, "encrypted.m3u8")]);
        var folder = library.Paths.DataDirectory!;
        using var cts = new CancellationTokenSource();
        var progress = new InlineProgress(state =>
        {
            if (state.Finished == 1) cts.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.DownloadAsync(5, folder, queue, progress, cts.Token));
        Assert.Single((await service.LoadAsync(5)).Episodes);
        Assert.Equal(new PlaybackCacheResult(0, 1, 1),
            await service.DownloadAsync(5, folder, queue, new InlineProgress(), CancellationToken.None));
        var offline = await service.LoadAsync(5);
        Assert.Single(offline.Episodes);
        Assert.Empty(Directory.EnumerateDirectories(offline.Folder!, "*.partial-*"));
    }

    private static NativePlaybackEntry Entry(int number, params string[] files)
    {
        var lines = files.Select(file => new NativePlaybackLine("Example", new(new Uri($"https://example.com/{file}")))).ToArray();
        return new NativePlaybackEntry(new PlaybackEpisode($"Episode {number}", lines[0].Stream.Url, number), lines);
    }

    private sealed class InlineProgress(Action<PlaybackCacheProgress>? callback = null) : IProgress<PlaybackCacheProgress>
    {
        public PlaybackCacheProgress? Last { get; private set; }

        public void Report(PlaybackCacheProgress value)
        {
            Last = value;
            callback?.Invoke(value);
        }
    }
}
