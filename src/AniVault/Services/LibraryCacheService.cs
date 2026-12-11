using System.IO;

namespace AniVault.Services;

internal static class LibraryCachePaths
{
    internal const string Thumbnails = "thumbnails";
    internal const string Schedule = "anime-schedule.json";
    internal const string OnlinePlayback = "OnlinePlayback";
}

public enum LibraryCacheKind { Thumbnails, Schedule, StalePlayback }

public sealed record CacheUsage(LibraryCacheKind Kind, long Bytes);
public sealed record CacheClearResult(long RemovedBytes, int SkippedFiles);

public interface ILibraryCacheService
{
    Task<IReadOnlyList<CacheUsage>> MeasureAsync();
    Task<CacheClearResult> ClearAsync(IReadOnlyCollection<LibraryCacheKind> kinds);
}

public sealed class LibraryCacheService(IAppPathService paths) : ILibraryCacheService
{
    public Task<IReadOnlyList<CacheUsage>> MeasureAsync() => Task.Run<IReadOnlyList<CacheUsage>>(() =>
        Enum.GetValues<LibraryCacheKind>().Select(kind => new CacheUsage(kind, Files(kind).Sum(item => item.File.Length))).ToArray());

    public Task<CacheClearResult> ClearAsync(IReadOnlyCollection<LibraryCacheKind> kinds) => Task.Run(() =>
    {
        long removed = 0;
        var skipped = 0;
        foreach (var kind in kinds.Distinct())
        {
            foreach (var (root, file) in Files(kind))
            {
                try
                {
                    // Never traverse cache directory links or follow a linked file.
                    if (!IsPlainDirectory(root) || !IsPlainDirectory(file.DirectoryName!)
                        || (File.GetAttributes(file.FullName) & FileAttributes.ReparsePoint) != 0)
                    {
                        skipped++;
                        continue;
                    }
                    var length = file.Length;
                    File.Delete(file.FullName);
                    removed += length;
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    skipped++;
                }
            }
        }
        return new CacheClearResult(removed, skipped);
    });

    private IEnumerable<(string Root, FileInfo File)> Files(LibraryCacheKind kind)
    {
        if (!paths.IsConfigured)
        {
            yield break;
        }
        foreach (var root in new[] { paths.DisposableCacheDirectory, paths.CacheDirectory }.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (IsPlainDirectory(root))
            {
                foreach (var file in FilesInRoot(kind, root))
                {
                    yield return (root, file);
                }
            }
        }
    }

    private static IEnumerable<FileInfo> FilesInRoot(LibraryCacheKind kind, string root)
    {
        var (directory, pattern) = kind switch
        {
            LibraryCacheKind.Thumbnails => (Path.Combine(root, LibraryCachePaths.Thumbnails), "poster-*.jpg"),
            LibraryCacheKind.Schedule => (root, LibraryCachePaths.Schedule),
            LibraryCacheKind.StalePlayback => (Path.Combine(root, LibraryCachePaths.OnlinePlayback), "*.media"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        if (!IsPlainDirectory(directory))
        {
            yield break;
        }

        var staleBefore = DateTime.UtcNow.AddDays(-1);
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles(pattern, new EnumerationOptions
        {
            AttributesToSkip = FileAttributes.ReparsePoint,
        }))
        {
            var accepted = kind switch
            {
                LibraryCacheKind.Thumbnails => int.TryParse(Path.GetFileNameWithoutExtension(file.Name).AsSpan("poster-".Length), out var id) && id > 0,
                LibraryCacheKind.StalePlayback => file.LastWriteTimeUtc < staleBefore
                    && Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name), "N", out _),
                _ => true,
            };
            if (accepted)
            {
                yield return file;
            }
        }
    }

    private static bool IsPlainDirectory(string directory)
    {
        var info = new DirectoryInfo(directory);
        return info.Exists && (info.Attributes & FileAttributes.ReparsePoint) == 0;
    }
}
