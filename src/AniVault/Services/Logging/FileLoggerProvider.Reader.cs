using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;

namespace AniVault.Services.Logging;

public sealed record LocalLogEntry(LogLevel Level, string Text);

public interface ILocalLogReader
{
    Task<IReadOnlyList<LocalLogEntry>> ReadRecentAsync(CancellationToken cancellationToken = default);
}

public sealed partial class FileLoggerProvider
{
    internal const int RecentEntryLimit = 400;
    private const int TailByteLimit = 128 * 1024;

    public async Task<IReadOnlyList<LocalLogEntry>> ReadRecentAsync(CancellationToken cancellationToken = default)
    {
        if (!_paths.IsConfigured)
        {
            return [];
        }

        FileStream? current = null;
        FileStream? rotated = null;
        try
        {
            int currentBytes;
            int rotatedBytes;
            // Pin both files before a writer can rotate them. Read the bounded tails outside the lock.
            lock (_gate)
            {
                current = OpenRead(Path.Combine(_paths.LogsDirectory, ActiveLogName));
                rotated = OpenRead(Path.Combine(_paths.LogsDirectory, RotatedLogName));
                currentBytes = PositionAtTail(current);
                rotatedBytes = PositionAtTail(rotated);
            }

            var entries = await ReadEntriesAsync(current, currentBytes, cancellationToken).ConfigureAwait(false);
            if (entries.Count < RecentEntryLimit)
            {
                var archive = await ReadEntriesAsync(rotated, rotatedBytes, cancellationToken).ConfigureAwait(false);
                entries.AddRange(archive.Take(RecentEntryLimit - entries.Count));
            }
            return entries;
        }
        finally
        {
            rotated?.Dispose();
            current?.Dispose();
        }
    }

    private static FileStream? OpenRead(string path)
    {
        try
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // A log may not exist yet, or it may already have been cleared.
            return null;
        }
    }

    private static int PositionAtTail(FileStream? stream)
    {
        if (stream is null)
        {
            return 0;
        }
        var length = stream.Length;
        // Include the byte before the cutoff to detect a boundary between complete lines.
        var count = (int)Math.Min(length, TailByteLimit + 1L);
        stream.Position = length - count;
        return count;
    }

    private static async Task<List<LocalLogEntry>> ReadEntriesAsync(FileStream? stream, int count, CancellationToken ct)
    {
        if (stream is null || count == 0)
        {
            return [];
        }
        var partialStart = stream.Position > 0;
        var bytes = new byte[count];
        var length = await stream.ReadAtLeastAsync(bytes, count, false, ct).ConfigureAwait(false);
        var start = partialStart ? Array.IndexOf(bytes, (byte)'\n', 0, length) + 1 : 0;
        if ((partialStart && start == 0) || length == start)
        {
            return [];
        }

        using var reader = new StringReader(Encoding.UTF8.GetString(bytes, start, length - start).TrimStart('\uFEFF'));
        var entries = new Queue<LocalLogEntry>();
        var entryText = new StringBuilder();
        var level = LogLevel.None;
        while (reader.ReadLine() is { } line)
        {
            if (ReadLevel(line) is { } nextLevel)
            {
                SaveEntry();
                level = nextLevel;
                entryText.Clear().Append(line);
            }
            else if (entryText.Length > 0)
            {
                entryText.AppendLine().Append(line);
            }
        }
        SaveEntry();
        return entries.Reverse().ToList();

        void SaveEntry()
        {
            if (entryText.Length > 0)
            {
                if (entries.Count == RecentEntryLimit)
                {
                    entries.Dequeue();
                }
                entries.Enqueue(new LocalLogEntry(level, entryText.ToString()));
            }
        }
    }

    private static LogLevel? ReadLevel(string line)
    {
        const int timestampLength = 23;
        if (line.Length < 30 || line.AsSpan(timestampLength, 2) is not " [" || line.AsSpan(28, 2) is not "] "
            || !DateTime.TryParseExact(line.AsSpan(0, timestampLength), TimestampFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _))
        {
            return null;
        }

        return line.AsSpan(timestampLength + 2, 3) switch
        {
            "TRC" => LogLevel.Trace,
            "DBG" => LogLevel.Debug,
            "INF" => LogLevel.Information,
            "WRN" => LogLevel.Warning,
            "ERR" => LogLevel.Error,
            "CRT" => LogLevel.Critical,
            "???" => LogLevel.None,
            _ => null,
        };
    }
}
