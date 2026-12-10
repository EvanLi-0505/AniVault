using System.Buffers;
using System.IO;
using System.IO.Compression;
using AniVault.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AniVault.Services.Backup;

internal sealed class BackupRestoreStagingException(string message, Exception? inner = null) : IOException(message, inner);

public sealed partial class BackupService
{
    private const string PendingRestore = ".anivault-restore";
    private const string Applying = "applying";
    private const string Committed = "committed";
    private const string Incoming = "incoming";
    private const string Original = "original";

    public Task StageRestoreAsync(string backupArchivePath, CancellationToken cancellationToken = default)
        => Task.Run(() => StageRestoreCoreAsync(backupArchivePath, cancellationToken), cancellationToken);

    private async Task StageRestoreCoreAsync(string backupArchivePath, CancellationToken ct)
    {
        var data = _paths.DataDirectory ?? throw new InvalidOperationException("The data directory is not configured.");
        var inspection = await InspectAsync(backupArchivePath, ct).ConfigureAwait(false);
        if (!inspection.IsValid)
        {
            throw new InvalidDataException(inspection.Error);
        }

        var staging = Path.Combine(data, $".anivault-restore-stage-{Guid.NewGuid():N}");
        try
        {
            var incoming = Path.Combine(staging, Incoming);
            foreach (var folder in RestoredFolders)
            {
                Directory.CreateDirectory(Path.Combine(incoming, folder));
            }
            Directory.CreateDirectory(Path.Combine(staging, Original));
            var formatVersion = inspection.Manifest!.FormatVersion;
            await ExtractRestoreAsync(backupArchivePath, incoming, formatVersion, ct).ConfigureAwait(false);
            ValidateRestoredDatabase(Path.Combine(incoming, "Database", "AniVault.db"), ct);
            var localFolders = await ReadOfflineFoldersAsync(ct).ConfigureAwait(false);
            var archivedFolders = await PrepareOfflineFoldersAsync(incoming, formatVersion, localFolders, ct).ConfigureAwait(false);
            await StageProtectedDownloadsAsync(staging, incoming, localFolders.Values, archivedFolders, ct).ConfigureAwait(false);
            await CommitStagedRestoreAsync(staging, Path.Combine(data, PendingRestore), ct).ConfigureAwait(false);
            _logger.LogInformation("Validated backup {File} and staged it for startup.", inspection.FileName);
        }
        finally
        {
            DeleteRetiredRestore(staging);
        }
    }

    private async Task CommitStagedRestoreAsync(string staging, string pending, CancellationToken ct)
    {
        const int maxAttempts = 4;
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if (Directory.Exists(pending) || File.Exists(pending))
            {
                throw new BackupRestoreStagingException("A restore is already pending.");
            }

            try
            {
                Directory.Move(staging, pending);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == maxAttempts || !Directory.Exists(staging))
                {
                    throw new BackupRestoreStagingException("Could not commit the validated restore directory.", ex);
                }

                _logger.LogInformation("Could not move the restore directory on attempt {Attempt}. Retrying with error {ErrorCode:X8}.",
                    attempt, ex.HResult);
                await Task.Delay(TimeSpan.FromMilliseconds(150 * attempt), ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task ExtractRestoreAsync(string archivePath, string incoming, int formatVersion, CancellationToken ct)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remaining = new Uri(incoming).IsUnc ? long.MaxValue : new DriveInfo(Path.GetPathRoot(incoming)!).AvailableFreeSpace;
        foreach (var entry in archive.Entries)
        {
            ct.ThrowIfCancellationRequested();
            if (entry.FullName == ManifestEntryName)
            {
                continue;
            }
            var relative = entry.FullName.Replace('\\', '/');
            var isDirectory = relative.EndsWith('/');
            var parts = relative.TrimEnd('/').Split('/');
            var offlineLink = formatVersion == CurrentFormatVersion && parts is ["Database", OfflineDownloadFolders.DirectoryName, _]
                && !isDirectory && OfflineDownloadFolders.TryGetMediaId(parts[2], out _)
                && entry.Length is > 0 and <= OfflineDownloadFolders.MaxPointerBytes;
            if (parts.Any(part => part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ')
                                  || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                || !RestoredFolders.Contains(parts[0], StringComparer.Ordinal)
                || parts[0] == "Database" && !offlineLink && relative is not ("Database/" or "Database/AniVault.db")
                || !isDirectory && parts.Length < 2
                || !paths.Add(string.Join('/', parts)))
            {
                throw new InvalidDataException("The backup contains an unsupported or duplicate path.");
            }
            var destination = Path.Combine(incoming, Path.Combine(parts));
            if (isDirectory)
            {
                Directory.CreateDirectory(destination);
                continue;
            }
            remaining -= entry.Length;
            if (remaining < 0)
            {
                throw new IOException("There is insufficient space to stage the backup.");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using var source = entry.Open();
            await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
            await CopyRestoreEntryAsync(source, output, entry.Length, ct).ConfigureAwait(false);
        }
    }

    private static async Task CopyRestoreEntryAsync(Stream source, Stream output, long length, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            long remaining = length;
            int count;
            while ((count = await source.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
            {
                remaining -= count;
                if (remaining < 0)
                {
                    throw new InvalidDataException("A backup entry exceeds its declared length.");
                }
                await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
            }
            if (remaining != 0)
            {
                throw new InvalidDataException("A backup entry has an invalid length.");
            }
            await output.FlushAsync(ct).ConfigureAwait(false);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static void ValidateRestoredDatabase(string file, CancellationToken ct)
    {
        var connection = new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadWrite, Pooling = false };
        using var sqlite = new SqliteConnection(connection.ToString());
        sqlite.Open();
        using var check = sqlite.CreateCommand();
        check.CommandText = "PRAGMA quick_check";
        if (!string.Equals(check.ExecuteScalar() as string, "ok", StringComparison.Ordinal))
        {
            throw new InvalidDataException("The backup database failed the SQLite integrity check.");
        }
        ct.ThrowIfCancellationRequested();
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(sqlite).Options);
        var known = db.Database.GetMigrations().ToArray();
        var applied = db.Database.GetAppliedMigrations().ToArray();
        check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN ('Media','Episodes','Tags','MediaTags','AppSettings')";
        if (applied.Length == 0 || !applied.SequenceEqual(known.Take(applied.Length)) || (long)check.ExecuteScalar()! != 5)
        {
            throw new InvalidDataException("The backup does not contain a supported AniVault database.");
        }
        // Fail in staging if an old schema cannot be upgraded.
        ct.ThrowIfCancellationRequested();
        db.Database.Migrate();
    }

    public BackupRestoreOutcome ApplyPendingRestore()
    {
        var data = _paths.DataDirectory ?? throw new InvalidOperationException("The data directory is not configured.");
        var pending = Path.Combine(data, PendingRestore);
        if (!Directory.Exists(pending))
        {
            return BackupRestoreOutcome.None;
        }

        var applying = Path.Combine(pending, Applying);
        var committed = Path.Combine(pending, Committed);
        if (File.Exists(committed))
        {
            RetireRestore(data, pending);
            return BackupRestoreOutcome.Completed;
        }

        if (File.Exists(applying))
        {
            RollBackRestore(data, pending);
            return BackupRestoreOutcome.RolledBack;
        }

        try
        {
            SqliteConnection.ClearAllPools();
            foreach (var folder in RestoredFolders)
            {
                Directory.CreateDirectory(Path.Combine(data, folder));
            }
            WriteRestoreMarker(applying);
            foreach (var folder in RestoredFolders)
            {
                var target = Path.Combine(data, folder);
                Directory.Move(target, Path.Combine(pending, Original, folder));
                Directory.Move(Path.Combine(pending, Incoming, folder), target);
            }
            MoveProtectedDownloads(data, pending, rollBack: false);
            WriteRestoreMarker(committed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Backup restore interrupted by {Failure}. Reinstating the original library.", ex.GetType().Name);
            RollBackRestore(data, pending);
            return BackupRestoreOutcome.RolledBack;
        }

        RetireRestore(data, pending);
        _logger.LogInformation("The staged backup was applied.");
        return BackupRestoreOutcome.Completed;
    }

    private void RollBackRestore(string data, string pending)
    {
        MoveProtectedDownloads(data, pending, rollBack: true);
        foreach (var folder in RestoredFolders.Reverse())
        {
            var original = Path.Combine(pending, Original, folder);
            if (!Directory.Exists(original))
            {
                continue;
            }
            var target = Path.Combine(data, folder);
            if (Directory.Exists(target))
            {
                Directory.Move(target, Path.Combine(pending, Incoming, folder));
            }
            Directory.Move(original, target);
        }
        RetireRestore(data, pending);
    }

    private void RetireRestore(string data, string pending)
    {
        // Remove the whole journal from the active path before deleting any of its contents.
        var retired = Path.Combine(data, $".anivault-restore-retired-{Guid.NewGuid():N}");
        Directory.Move(pending, retired);
        DeleteRetiredRestore(retired);
    }

    private static void WriteRestoreMarker(string file)
    {
        var temporary = file + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.WriteThrough))
        {
            stream.WriteByte(1);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, file);
    }

    private void DeleteRetiredRestore(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Restore scratch cleanup failed: {Failure}.", ex.GetType().Name);
        }
    }
}
