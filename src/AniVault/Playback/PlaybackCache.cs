using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using AniVault.Metadata;
using AniVault.Services;

namespace AniVault.Playback;

public sealed record OfflineEpisode(string Title, int? Number, string Path, int? Height = null)
{
    public override string ToString() => Title;
}

public sealed record OfflineSeason(string? Folder, IReadOnlyList<OfflineEpisode> Episodes);
public sealed record PlaybackCacheProgress(int Finished, int Total, string Episode, bool IsArchiving = false,
    double? EpisodeFraction = null, long BytesReceived = 0, double BytesPerSecond = 0);
public sealed record PlaybackCacheResult(int Saved, int AlreadySaved, int Unavailable,
    string? ArchivePath = null, bool ArchiveFailed = false)
{
    internal ProviderAccessException? PausedBy { get; init; }
}

public interface IPlaybackCache
{
    Task<OfflineSeason> LoadAsync(int mediaId);
    Task<IReadOnlyList<int>> ProbeQualitiesAsync(NativePlaybackQueue queue, CancellationToken cancellationToken);
    Task<PlaybackCacheResult> DownloadAsync(int mediaId, string destination, NativePlaybackQueue queue,
        IProgress<PlaybackCacheProgress> progress, CancellationToken cancellationToken, int? height = null,
        bool createArchive = false);
}

public sealed class PlaybackCache(IAppPathService paths, IPlaybackCatalog catalog, IHttpClientFactory clients) : IPlaybackCache
{
    internal const string ClientName = "playback-download";
    private readonly SemaphoreSlim _downloadGate = new(1);
    private sealed record EpisodeIndex(string Title, int? Number, string FileName, int? Height = null);

    public Task<OfflineSeason> LoadAsync(int mediaId) => Task.Run(async () =>
    {
        try
        {
            var folder = await OfflineDownloadFolders.ReadAsync(paths, mediaId).ConfigureAwait(false);
            if (folder is null || !Directory.Exists(folder))
            {
                return new OfflineSeason(null, []);
            }

            var episodes = Directory.EnumerateDirectories(folder, "episode-*")
                .Take(300).Select(ReadEpisode).OfType<OfflineEpisode>()
                .OrderBy(episode => episode.Number ?? int.MaxValue)
                .ThenBy(episode => episode.Path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return new OfflineSeason(folder, episodes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or UriFormatException)
        {
            return new OfflineSeason(null, []);
        }
    });

    public async Task<IReadOnlyList<int>> ProbeQualitiesAsync(NativePlaybackQueue queue, CancellationToken cancellationToken)
    {
        if (!await catalog.IsEnabledAsync().ConfigureAwait(false))
        {
            return [];
        }

        using var client = clients.CreateClient(ClientName);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var streams = queue.Entries.Where(entry => entry.Lines.Count > 0).Take(3)
            .SelectMany(entry => entry.Lines.Take(3)).Select(line => line.Stream).Distinct().ToArray();
        var sampled = streams.GroupBy(stream => (stream.Provider,
            Host: stream.Url.IsAbsoluteUri ? stream.Url.IdnHost : string.Empty)).Take(2);
        var results = await Task.WhenAll(sampled.Select(group => ProbeSourceAsync(client,
            group.Take(group.Key.Provider == PlaybackProvider.Xifan ? 1 : 2), deadline.Token))).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return results.SelectMany(heights => heights).Distinct().OrderDescending().ToArray();
    }

    private async Task<IReadOnlyList<int>> ProbeSourceAsync(HttpClient client, IEnumerable<PlaybackStream> streams, CancellationToken ct)
    {
        try
        {
            foreach (var stream in streams)
            {
                if (ct.IsCancellationRequested)
                {
                    break;
                }
                var heights = await ProbeLineAsync(client, stream, ct).ConfigureAwait(false);
                if (heights.Count > 0)
                {
                    return heights;
                }
            }
        }
        catch (ProviderAccessException)
        {
            // Stop sampling this source after a challenge or rate limit.
        }
        return [];
    }

    private async Task<IReadOnlyList<int>> ProbeLineAsync(HttpClient client, PlaybackStream stream, CancellationToken ct)
    {
        try
        {
            var address = await catalog.ResolveStreamAsync(stream, ct, allowBrowserRetry: false, qualityProbe: true).ConfigureAwait(false);
            if (address is null || !PlaybackCatalog.IsDirectMedia(address))
            {
                return [];
            }
            if (!address.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
            {
                return stream.Height is > 0 and var height ? [height] : [];
            }

            var (lines, origin) = await ReadHlsAsync(client, address, stream, ct).ConfigureAwait(false);
            var variants = OfflineHls.ReadVariants(lines, origin);
            return variants.Count == 0 && stream.Height is > 0 and var declared && lines.Contains("#EXT-X-ENDLIST")
                ? [declared]
                : variants.Where(variant => variant.Height.HasValue).Select(variant => variant.Height!.Value).ToArray();
        }
        catch (Exception ex) when (ex is not ProviderAccessException && ex is (HttpRequestException or IOException
                                   or InvalidDataException or JsonException or RegexMatchTimeoutException or OperationCanceledException))
        {
            return [];
        }
    }

    public async Task<PlaybackCacheResult> DownloadAsync(int mediaId, string destination, NativePlaybackQueue queue,
        IProgress<PlaybackCacheProgress> progress, CancellationToken cancellationToken, int? height = null,
        bool createArchive = false)
    {
        await _downloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await DownloadCoreAsync(mediaId, destination, queue, progress, height, createArchive, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _downloadGate.Release();
        }
    }

    private async Task<PlaybackCacheResult> DownloadCoreAsync(int mediaId, string destination, NativePlaybackQueue queue,
        IProgress<PlaybackCacheProgress> progress, int? height, bool createArchive, CancellationToken ct)
    {
        if (queue.DownloadEntryIndex is { } invalid && (invalid < 0 || invalid >= queue.Entries.Count))
        {
            throw new ArgumentOutOfRangeException(nameof(queue));
        }
        var total = queue.DownloadEntryIndex is null ? queue.Entries.Count : 1;
        if (!await catalog.IsEnabledAsync().ConfigureAwait(false))
        {
            return new(0, 0, total);
        }

        var parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        var suffix = queue.DownloadEntryIndex is null && height is > 0 ? FormattableString.Invariant($"-{height}p") : string.Empty;
        var folder = Path.Combine(parent, GetFolderName(queue.Title, mediaId) + suffix);
        if (queue.DownloadEntryIndex is not null
            && await OfflineDownloadFolders.ReadAsync(paths, mediaId, ct).ConfigureAwait(false) is { } linked
            && Directory.Exists(linked) && string.Equals(Path.GetDirectoryName(linked), parent, StringComparison.OrdinalIgnoreCase))
        {
            folder = linked;
        }
        if (new Uri(folder).IsUnc)
        {
            throw new IOException("Offline playback requires a local folder.");
        }

        Directory.CreateDirectory(folder);
        using var client = clients.CreateClient(ClientName);
        var saved = 0;
        var existing = 0;
        var unavailable = 0;
        var registered = false;
        var slots = new List<string>(queue.Entries.Count);
        var numbers = queue.Entries.GroupBy(entry => entry.Episode.Number).ToDictionary(group => group.Key ?? 0, group => group.Count());
        var indices = queue.DownloadEntryIndex is { } selected
            ? Enumerable.Range(selected, 1) : Enumerable.Range(0, queue.Entries.Count);
        var finished = 0;
        foreach (var i in indices)
        {
            ct.ThrowIfCancellationRequested();
            var entry = queue.Entries[i];
            var current = new PlaybackCacheProgress(finished, total, entry.DisplayTitle);
            progress.Report(current);
            var slot = entry.Episode.Number is > 0 and var number && numbers[number] == 1
                ? FormattableString.Invariant($"episode-n{number:000000}")
                : FormattableString.Invariant($"episode-i{i + 1:000000}");
            var target = Path.Combine(folder, slot);
            slots.Add(target);
            if (ReadEpisode(target) is not null)
            {
                existing++;
            }
            else if (!await catalog.IsEnabledAsync().ConfigureAwait(false))
            {
                unavailable += total - finished;
                break;
            }
            else
            {
                try
                {
                    if (!Directory.Exists(target) && await DownloadEpisodeAsync(client, entry, target, height, progress, current, ct).ConfigureAwait(false))
                    {
                        saved++;
                    }
                    else
                    {
                        unavailable++;
                    }
                }
                catch (ProviderAccessException ex) when (!ct.IsCancellationRequested)
                {
                    return new PlaybackCacheResult(saved, existing, unavailable) { PausedBy = ex };
                }
            }

            if (!registered && saved + existing > 0)
            {
                await OfflineDownloadFolders.SaveAsync(paths, mediaId, folder, CancellationToken.None).ConfigureAwait(false);
                registered = true;
            }
            finished++;
        }
        progress.Report(new(total, total, string.Empty));
        var result = new PlaybackCacheResult(saved, existing, unavailable);
        if (!createArchive || queue.DownloadEntryIndex is not null || unavailable > 0 || slots.Count == 0)
        {
            return result;
        }

        try
        {
            progress.Report(new(slots.Count, slots.Count, string.Empty, IsArchiving: true));
            var archivePath = await Task.Run(() => ArchiveAsync(folder, slots, ct), ct).ConfigureAwait(false);
            return result with { ArchivePath = archivePath };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return result with { ArchiveFailed = true };
        }
    }

    private static async Task<string> ArchiveAsync(string folder, IReadOnlyList<string> slots, CancellationToken ct)
    {
        var archivePath = folder + ".zip";
        var temporary = archivePath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Cannot archive a linked cache directory.");
            }

            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65_536, FileOptions.Asynchronous))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var slot in slots)
                {
                    ct.ThrowIfCancellationRequested();
                    if ((File.GetAttributes(slot) & FileAttributes.ReparsePoint) != 0)
                    {
                        throw new IOException("Cannot archive a linked episode directory.");
                    }

                    var cached = ReadEpisode(slot) ?? throw new IOException("The episode is no longer available.");
                    var playlistAssets = cached.Path.EndsWith(".m3u8", StringComparison.Ordinal)
                        ? OfflineHls.GetLocalAssets(cached.Path) ?? throw new IOException("Incomplete local playlist.") : [];
                    var files = playlistAssets.Select(name => Path.Combine(slot, name))
                        .Append(cached.Path).Append(Path.Combine(slot, "episode.json")).Distinct();
                    foreach (var file in files)
                    {
                        ct.ThrowIfCancellationRequested();
                        if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                        {
                            throw new IOException("Cannot archive a linked media file.");
                        }
                        var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                        var entry = archive.CreateEntry(relative, CompressionLevel.NoCompression);
                        await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                            65_536, FileOptions.Asynchronous | FileOptions.SequentialScan);
                        await using var output = entry.Open();
                        await input.CopyToAsync(output, ct).ConfigureAwait(false);
                    }
                }
            }

            ct.ThrowIfCancellationRequested();
            File.Move(temporary, archivePath, overwrite: true);
            return archivePath;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private sealed class EpisodeTransfer(IProgress<PlaybackCacheProgress> progress, PlaybackCacheProgress current)
    {
        private long _bytes;
        private long _sampleBytes;
        private long _sampleTime = Stopwatch.GetTimestamp();

        public void Report(int read, double? fraction, bool complete)
        {
            _bytes += read;
            var elapsed = Stopwatch.GetElapsedTime(_sampleTime);
            if (elapsed.TotalMilliseconds < 300 && !(complete && fraction == 1))
            {
                return;
            }
            var speed = (_bytes - _sampleBytes) / Math.Max(elapsed.TotalSeconds, 0.1);
            progress.Report(current with { BytesReceived = _bytes, BytesPerSecond = speed, EpisodeFraction = fraction });
            _sampleTime = Stopwatch.GetTimestamp();
            _sampleBytes = _bytes;
        }
    }

    private async Task<bool> DownloadEpisodeAsync(HttpClient client, NativePlaybackEntry entry, string target, int? height,
        IProgress<PlaybackCacheProgress> progress, PlaybackCacheProgress current, CancellationToken ct)
    {
        foreach (var line in entry.Lines)
        {
            ct.ThrowIfCancellationRequested();
            var temporary = $"{target}.partial-{Guid.NewGuid():N}";
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromMinutes(30));
                var token = timeout.Token;
                var address = await catalog.ResolveStreamAsync(line.Stream, token).ConfigureAwait(false);
                if (address is null)
                {
                    continue;
                }

                var extension = Path.GetExtension(address.AbsolutePath).ToLowerInvariant();
                if (extension is not (".mp4" or ".mkv" or ".webm" or ".m3u8")
                    || (extension != ".m3u8" && height.HasValue && line.Stream.Height != height))
                {
                    continue;
                }

                Directory.CreateDirectory(temporary);
                var name = "video" + extension;
                var actualHeight = line.Stream.Height;
                var transfer = new EpisodeTransfer(progress, current);
                if (extension == ".m3u8")
                {
                    actualHeight = await SaveHlsAsync(client, address, line.Stream, temporary, name, height, transfer, token).ConfigureAwait(false);
                }
                else
                {
                    await SaveAssetAsync(client, address, line.Stream, Path.Combine(temporary, name), transfer, 0, 1, token).ConfigureAwait(false);
                }

                var index = new EpisodeIndex(entry.DisplayTitle, entry.Episode.Number, name, actualHeight);
                await File.WriteAllTextAsync(Path.Combine(temporary, "episode.json"), JsonSerializer.Serialize(index), token)
                    .ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                Directory.Move(temporary, target);
                return true;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is not ProviderAccessException && ex is
                (HttpRequestException or IOException or InvalidDataException or JsonException or RegexMatchTimeoutException or OperationCanceledException))
            {
                // An expired or unsupported line can be replaced by another line for this episode.
            }
            finally
            {
                if (Directory.Exists(temporary))
                {
                    try { Directory.Delete(temporary, recursive: true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        return false;
    }

    private static async Task<int?> SaveHlsAsync(HttpClient client, Uri address, PlaybackStream line, string folder, string name,
        int? height, EpisodeTransfer transfer, CancellationToken ct)
    {
        var actualHeight = line.Height;
        for (var depth = 0; depth < 3; depth++)
        {
            var (lines, origin) = await ReadHlsAsync(client, address, line, ct).ConfigureAwait(false);
            if (lines.Any(item => item.StartsWith("#EXT-X-STREAM-INF:", StringComparison.Ordinal)))
            {
                var variant = OfflineHls.ReadVariants(lines, origin)
                    .Where(variant => !height.HasValue || variant.Height == height)
                    .OrderByDescending(variant => variant.Bandwidth).FirstOrDefault()
                    ?? throw new InvalidDataException("The requested HLS variant is unavailable.");
                actualHeight = variant.Height;
                address = variant.Address;
                continue;
            }
            if (height.HasValue && actualHeight != height)
            {
                throw new InvalidDataException("This playlist does not advertise the requested resolution.");
            }

            var plan = OfflineHls.PlanMedia(lines, origin);
            for (var index = 0; index < plan.Files.Count; index++)
            {
                var file = plan.Files[index];
                await SaveAssetAsync(client, file.Address, line, Path.Combine(folder, file.Name), transfer,
                    index, plan.Files.Count, ct).ConfigureAwait(false);
            }

            var playlist = Path.Combine(folder, name);
            await File.WriteAllTextAsync(playlist, plan.Playlist, ct).ConfigureAwait(false);
            if (!OfflineHls.IsLocalPlaylist(playlist))
            {
                throw new InvalidDataException("Invalid local playlist.");
            }
            return actualHeight;
        }

        throw new InvalidDataException("Too many nested HLS playlists.");
    }

    private static async Task<(string[] Lines, Uri Origin)> ReadHlsAsync(HttpClient client, Uri address, PlaybackStream line,
        CancellationToken ct)
    {
        using var response = await OpenAsync(client, address, line, ct).ConfigureAwait(false);
        await response.Content.LoadIntoBufferAsync(OfflineHls.MaxPlaylistBytes, ct).ConfigureAwait(false);
        var lines = OfflineHls.ReadLines(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        if (lines.Any(item => item.StartsWith("#EXT-X-SESSION-KEY:", StringComparison.Ordinal)))
        {
            throw new InvalidDataException("Encrypted HLS is not supported for offline playback.");
        }
        return (lines, response.RequestMessage?.RequestUri ?? address);
    }

    private static async Task SaveAssetAsync(HttpClient client, Uri address, PlaybackStream line, string file,
        EpisodeTransfer transfer, int index, int total, CancellationToken ct)
    {
        using var response = await OpenAsync(client, address, line, ct).ConfigureAwait(false);
        if (response.Content.Headers.ContentType?.MediaType is "text/html" or "application/json" || response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidDataException("The resource was not a complete media file.");
        }

        await using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true);
        await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[64 * 1024];
        var expected = response.Content.Headers.ContentLength;
        int received;
        while ((received = await input.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false)) > 0)
        {
            await output.WriteAsync(buffer.AsMemory(0, received), ct).ConfigureAwait(false);
            double? portion = expected is > 0 ? Math.Min(1, (double)output.Length / expected.Value) : total > 1 ? 0 : null;
            transfer.Report(received, (index + portion) / total, complete: false);
        }
        if (output.Length == 0 || expected is { } size && output.Length != size)
        {
            throw new InvalidDataException("Incomplete media file.");
        }
        transfer.Report(0, (index + 1d) / total, complete: true);
    }

    internal static async Task<HttpResponseMessage> OpenAsync(HttpClient client, Uri address, PlaybackStream line, CancellationToken ct,
        Action<HttpRequestMessage>? configure = null)
    {
        for (var redirects = 0; redirects < 6; redirects++)
        {
            if (PlaybackCatalog.TryHttpsUrl(address.AbsoluteUri) is null)
            {
                break;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            configure?.Invoke(request);
            if (line.Provider == PlaybackProvider.Girigiri || WebsiteEpisodes.HasDirectLines(line.Provider))
            {
                request.Headers.Referrer = new Uri(line.Url.GetLeftPart(UriPartial.Authority) + "/");
            }

            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                return response;
            }

            using (response)
            {
                if ((int)response.StatusCode is < 300 or >= 400 || response.Headers.Location is not { } location
                    || !Uri.TryCreate(address, location, out var redirect))
                {
                    response.EnsureSuccessStatusCode();
                    break;
                }
                address = redirect;
            }
        }

        throw new HttpRequestException("The media address redirected to an unsupported URL.");
    }

    private static OfflineEpisode? ReadEpisode(string folder)
    {
        try
        {
            if (Path.GetFileName(folder).Contains(".partial-", StringComparison.Ordinal) || !Directory.Exists(folder))
            {
                return null;
            }

            var record = new FileInfo(Path.Combine(folder, "episode.json"));
            if (!record.Exists || record.Length > 16_384
                || JsonSerializer.Deserialize<EpisodeIndex>(File.ReadAllText(record.FullName)) is not { } index
                || index.FileName is not ("video.mp4" or "video.mkv" or "video.webm" or "video.m3u8"))
            {
                return null;
            }

            var file = new FileInfo(Path.Combine(folder, index.FileName));
            return file.Exists && file.Length > 0 && (index.FileName != "video.m3u8" || OfflineHls.IsLocalPlaylist(file.FullName))
                ? new(index.Title, index.Number, file.FullName, index.Height)
                : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static string GetFolderName(string title, int mediaId)
    {
        var name = string.Concat(title.Where(c => !char.IsControl(c) && !Path.GetInvalidFileNameChars().Contains(c)).Take(72)).Trim(' ', '.');
        return FormattableString.Invariant($"AniVault-{mediaId}-{name}");
    }
}
