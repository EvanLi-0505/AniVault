using System.IO;
using System.Net;
using AniVault.Models;
using AniVault.Playback;
using AniVault.Services;

namespace AniVault.Tests;

public sealed class PlaybackCacheTests
{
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
