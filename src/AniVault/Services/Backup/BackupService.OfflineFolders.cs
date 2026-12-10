using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace AniVault.Services.Backup;

public sealed partial class BackupService
{
    private const string ProtectedDownloadsName = "protected-downloads.json";
    private sealed record ProtectedDownload(string RelativePath, bool IsDirectory);

    private sealed record WorkIdentity(string CreatedAt, int MediaType, string Title)
    {
        internal bool Matches(WorkIdentity other)
            => CreatedAt == other.CreatedAt
                && (!CreatedAt.StartsWith("0001-01-01", StringComparison.Ordinal)
                    || MediaType == other.MediaType && Title == other.Title);
    }

    private async Task<Dictionary<int, string>> ReadOfflineFoldersAsync(CancellationToken ct)
    {
        var folders = new Dictionary<int, string>();
        foreach (var id in OfflineDownloadFolders.GetMediaIds(_paths).Order())
        {
            ct.ThrowIfCancellationRequested();
            if (await OfflineDownloadFolders.ReadAsync(_paths, id, ct).ConfigureAwait(false) is { } folder)
            {
                folders.Add(id, folder);
            }
        }
        return folders;
    }

    private static async Task AddOfflineFoldersAsync(ZipArchive archive, IEnumerable<KeyValuePair<int, string>> associations,
        CancellationToken ct)
    {
        foreach (var (id, folder) in associations)
        {
            ct.ThrowIfCancellationRequested();
            var name = OfflineFolderEntryPrefix + OfflineDownloadFolders.PointerName(id);
            await using var entry = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
            await entry.WriteAsync(Encoding.UTF8.GetBytes(folder), ct).ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<string>> PrepareOfflineFoldersAsync(string incoming, int version, IReadOnlyDictionary<int, string> localFolders,
        CancellationToken ct)
    {
        var archivedFolders = new List<string>();
        var database = Path.Combine(incoming, "Database");
        var directory = Path.Combine(database, OfflineDownloadFolders.DirectoryName);
        var databaseFile = Path.Combine(database, "AniVault.db");
        if (version == LegacyFormatVersion)
        {
            await PreserveLegacyOfflineFoldersAsync(directory, databaseFile, localFolders, ct).ConfigureAwait(false);
        }
        else if (Directory.Exists(directory))
        {
            var works = await ReadWorkIdentitiesAsync(databaseFile, ct).ConfigureAwait(false);
            foreach (var id in OfflineDownloadFolders.EnumerateIds(directory))
            {
                ct.ThrowIfCancellationRequested();
                var folder = await OfflineDownloadFolders.ReadFileAsync(directory, id, baseDirectory: null, ct).ConfigureAwait(false);
                if (!works.ContainsKey(id) || folder is null)
                {
                    throw new InvalidDataException("The backup contains an invalid offline download folder association.");
                }
                archivedFolders.Add(folder);
            }
        }

        // The index is part of Database, so restore and rollback switch it together with the SQLite file.
        // A complete index also prevents stale cache entries from attaching to restored media IDs.
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, OfflineDownloadFolders.RestoredIndexMarker), string.Empty, ct)
            .ConfigureAwait(false);
        return archivedFolders;
    }

    private async Task PreserveLegacyOfflineFoldersAsync(string directory, string databaseFile,
        IReadOnlyDictionary<int, string> localFolders, CancellationToken ct)
    {
        if (localFolders.Count == 0 || !File.Exists(_paths.DatabaseFilePath))
        {
            return;
        }

        Dictionary<int, WorkIdentity> local;
        try
        {
            local = await ReadWorkIdentitiesAsync(_paths.DatabaseFilePath, ct).ConfigureAwait(false);
        }
        catch (SqliteException ex)
        {
            // A damaged local database must not prevent restoring a valid older backup.
            _logger.LogWarning("Could not verify existing offline associations during restore ({ErrorCode}).", ex.SqliteErrorCode);
            return;
        }

        var restored = await ReadWorkIdentitiesAsync(databaseFile, ct).ConfigureAwait(false);
        foreach (var (id, folder) in localFolders)
        {
            ct.ThrowIfCancellationRequested();
            if (local.TryGetValue(id, out var previous) && restored.TryGetValue(id, out var work) && work.Matches(previous))
            {
                await OfflineDownloadFolders.WriteAsync(directory, id, folder, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task<Dictionary<int, WorkIdentity>> ReadWorkIdentitiesAsync(string databaseFile, CancellationToken ct)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = databaseFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(ct).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, CreatedAt, MediaType, Title FROM Media";
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        var works = new Dictionary<int, WorkIdentity>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            works.Add(reader.GetInt32(0), new WorkIdentity(reader.GetString(1), reader.GetInt32(2), reader.GetString(3)));
        }
        return works;
    }

    private async Task StageProtectedDownloadsAsync(string staging, string incoming, ICollection<string> localFolders,
        IReadOnlyList<string> archivedFolders, CancellationToken ct)
    {
        var data = _paths.DataDirectory!;
        var local = localFolders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var downloads = local.Concat(archivedFolders).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(path => path.Length);
        var protectedItems = new List<ProtectedDownload>();
        foreach (var folder in downloads)
        {
            ct.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(data, folder);
            if (!IsRestoredChildPath(relative) || protectedItems.Any(item => item.IsDirectory
                && relative.StartsWith(item.RelativePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            if (!local.Contains(folder) && (!Directory.Exists(folder)
                || !Directory.EnumerateDirectories(folder, "episode-*").Take(300)
                    .Any(episode => File.Exists(Path.Combine(episode, "episode.json")))))
            {
                // An archived association alone must not keep an unrelated artwork directory.
                continue;
            }
            if (Directory.Exists(folder))
            {
                protectedItems.Add(new ProtectedDownload(relative, true));
            }
            if (File.Exists(folder + ".zip"))
            {
                protectedItems.Add(new ProtectedDownload(relative + ".zip", false));
            }
        }

        if (protectedItems.Count == 0)
        {
            return;
        }

        // Keep the existing download even when an older ZIP also carried a copy under artwork.
        foreach (var item in protectedItems)
        {
            ct.ThrowIfCancellationRequested();
            var archived = Path.Combine(incoming, item.RelativePath);
            if (Directory.Exists(archived))
            {
                Directory.Delete(archived, recursive: true);
            }
            else if (File.Exists(archived))
            {
                File.Delete(archived);
            }
        }
        await using var plan = File.Create(Path.Combine(staging, ProtectedDownloadsName));
        await JsonSerializer.SerializeAsync(plan, protectedItems, cancellationToken: ct).ConfigureAwait(false);
    }

    private static void MoveProtectedDownloads(string data, string pending, bool rollBack)
    {
        var plan = Path.Combine(pending, ProtectedDownloadsName);
        if (!File.Exists(plan))
        {
            return;
        }
        using var stream = File.OpenRead(plan);
        var items = JsonSerializer.Deserialize<List<ProtectedDownload>>(stream) ?? [];
        var journal = Path.Combine(pending, Original);
        foreach (var item in items)
        {
            if (!IsRestoredChildPath(item.RelativePath))
            {
                throw new InvalidDataException("Invalid protected download path in the restore journal.");
            }
            var topFolder = item.RelativePath.Split(Path.DirectorySeparatorChar, 2)[0];
            if (!Directory.Exists(Path.Combine(journal, topFolder)))
            {
                continue;
            }

            var saved = Path.Combine(journal, item.RelativePath);
            var live = Path.Combine(data, item.RelativePath);
            var (from, to) = rollBack ? (live, saved) : (saved, live);
            var fromExists = item.IsDirectory ? Directory.Exists(from) : File.Exists(from);
            if (!fromExists || rollBack && (Directory.Exists(to) || File.Exists(to)))
            {
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            if (item.IsDirectory)
            {
                Directory.Move(from, to);
            }
            else
            {
                File.Move(from, to);
            }
        }
    }

    private static bool IsRestoredChildPath(string relative)
    {
        var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
        return !Path.IsPathRooted(relative) && parts.Length > 1
            && RestoredFolders.Contains(parts[0], StringComparer.OrdinalIgnoreCase)
            && parts.All(part => part.Length > 0 && part is not ("." or "..") && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }
}
