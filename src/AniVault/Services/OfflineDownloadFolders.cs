using System.Globalization;
using System.IO;
using System.Text;

namespace AniVault.Services;

internal static class OfflineDownloadFolders
{
    internal const string DirectoryName = "OfflinePlayback";
    internal const string RestoredIndexMarker = ".restored";
    internal const int MaxPointerBytes = 128 * 1024;
    private static readonly UTF8Encoding PointerEncoding = new(false, true);

    internal static bool TryGetMediaId(string fileName, out int id)
    {
        id = 0;
        return fileName.EndsWith(".txt", StringComparison.Ordinal)
            && int.TryParse(fileName.AsSpan(0, fileName.Length - 4), NumberStyles.None, CultureInfo.InvariantCulture, out id)
            && id > 0 && PointerName(id) == fileName;
    }

    internal static IEnumerable<int> GetMediaIds(IAppPathService paths)
    {
        var directory = Path.Combine(paths.DatabaseDirectory, DirectoryName);
        var ids = EnumerateIds(directory);
        return File.Exists(Path.Combine(directory, RestoredIndexMarker))
            ? ids : ids.Union(EnumerateIds(Path.Combine(paths.CacheDirectory, DirectoryName)));
    }

    internal static IEnumerable<int> EnumerateIds(string directory)
    {
        if (Directory.Exists(directory))
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.txt"))
            {
                if (TryGetMediaId(Path.GetFileName(file), out var id))
                {
                    yield return id;
                }
            }
        }
    }

    internal static async Task<string?> ReadAsync(IAppPathService paths, int mediaId, CancellationToken ct = default)
    {
        if (!paths.IsConfigured || mediaId <= 0)
        {
            return null;
        }
        var directory = Path.Combine(paths.DatabaseDirectory, DirectoryName);
        var folder = await ReadFileAsync(directory, mediaId, paths.DataDirectory, ct).ConfigureAwait(false);
        if (folder is not null || File.Exists(Path.Combine(directory, RestoredIndexMarker)))
        {
            return folder;
        }
        return await ReadFileAsync(Path.Combine(paths.CacheDirectory, DirectoryName), mediaId, paths.DataDirectory, ct)
            .ConfigureAwait(false);
    }

    internal static async Task<string?> ReadFileAsync(string directory, int mediaId, string? baseDirectory, CancellationToken ct)
    {
        try
        {
            await using var input = new FileStream(Path.Combine(directory, PointerName(mediaId)), FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.Asynchronous);
            var length = input.Length;
            if (length is <= 0 or > MaxPointerBytes)
            {
                return null;
            }
            var bytes = new byte[(int)length];
            await input.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
            return ResolveLocalFolder(PointerEncoding.GetString(bytes).TrimStart('\uFEFF'), baseDirectory);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or DecoderFallbackException)
        {
            return null;
        }
    }

    internal static string? ResolveLocalFolder(string path, string? baseDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            return null;
        }

        try
        {
            var absolute = Path.IsPathFullyQualified(path);
            // A relative pointer is valid only when read from a known AniVault data directory.
            if (!absolute && (baseDirectory is null || Path.IsPathRooted(path)))
            {
                return null;
            }
            var full = absolute ? Path.GetFullPath(path) : Path.GetFullPath(path, baseDirectory!);
            // Permit only ordinary drive-letter paths, excluding UNC, devices and alternate streams.
            var root = Path.GetPathRoot(full);
            return root is { Length: 3 } && char.IsAsciiLetter(root[0]) && root[1] == ':' && !full.AsSpan(3).Contains(':')
                ? Path.TrimEndingDirectorySeparator(full) : null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    internal static Task SaveAsync(IAppPathService paths, int id, string folder, CancellationToken ct)
        => WriteAsync(Path.Combine(paths.DatabaseDirectory, DirectoryName), id, Path.GetRelativePath(paths.DataDirectory!, folder), ct);

    internal static async Task WriteAsync(string directory, int id, string value, CancellationToken ct)
    {
        Directory.CreateDirectory(directory);
        var pointer = Path.Combine(directory, PointerName(id));
        var temporary = pointer + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, value, ct).ConfigureAwait(false);
            File.Move(temporary, pointer, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static string PointerName(int id) => id.ToString(CultureInfo.InvariantCulture) + ".txt";
}
