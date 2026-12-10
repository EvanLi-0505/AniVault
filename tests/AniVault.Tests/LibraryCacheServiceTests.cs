using System.IO;
using AniVault.Services;

namespace AniVault.Tests;

public sealed class LibraryCacheServiceTests
{
    [Fact]
    public async Task ClearsOnlySelectedRecognizedCacheFiles()
    {
        using var library = new TestLibrary();
        var thumbs = Directory.CreateDirectory(Path.Combine(library.Paths.CacheDirectory, "thumbnails")).FullName;
        var thumbnail = Path.Combine(thumbs, "poster-12.jpg");
        var schedule = Path.Combine(library.Paths.CacheDirectory, "anime-schedule.json");
        var pointers = Directory.CreateDirectory(Path.Combine(library.Paths.CacheDirectory, "OfflinePlayback")).FullName;
        var legacy = Path.Combine(pointers, "12.txt");
        var unknown = Path.Combine(thumbs, "family-photo.jpg");
        await File.WriteAllBytesAsync(thumbnail, new byte[120]);
        await File.WriteAllBytesAsync(schedule, new byte[30]);
        await File.WriteAllTextAsync(legacy, @"D:\Episodes");
        await File.WriteAllBytesAsync(unknown, new byte[500]);

        var service = new LibraryCacheService(library.Paths);
        var before = await service.MeasureAsync();
        Assert.Equal(120, before.Single(item => item.Kind == LibraryCacheKind.Thumbnails).Bytes);
        Assert.Equal(150, before.Sum(item => item.Bytes));
        var result = await service.ClearAsync([LibraryCacheKind.Thumbnails]);
        Assert.Equal(new CacheClearResult(120, 0), result);
        Assert.False(File.Exists(thumbnail));
        Assert.True(File.Exists(schedule) && File.Exists(legacy) && File.Exists(unknown));
        Assert.Equal(30, (await service.MeasureAsync()).Sum(item => item.Bytes));
    }

    [Fact]
    public async Task SkipsCurrentAndLockedPlaybackFiles()
    {
        using var library = new TestLibrary();
        var folder = Directory.CreateDirectory(Path.Combine(library.Paths.CacheDirectory, "OnlinePlayback")).FullName;
        var stale = Path.Combine(folder, $"{Guid.NewGuid():N}.media");
        var recent = Path.Combine(folder, $"{Guid.NewGuid():N}.media");
        var locked = Path.Combine(folder, $"{Guid.NewGuid():N}.media");
        foreach (var file in new[] { stale, recent, locked })
        {
            await File.WriteAllBytesAsync(file, new byte[96]);
        }
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-2));
        File.SetLastWriteTimeUtc(locked, DateTime.UtcNow.AddDays(-2));

        var service = new LibraryCacheService(library.Paths);
        using var handle = File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.Read);
        var result = await service.ClearAsync([LibraryCacheKind.StalePlayback]);
        Assert.Equal(new CacheClearResult(96, 1), result);
        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(recent) && File.Exists(locked));
    }
}
