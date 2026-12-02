using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using AniVault.Services;

namespace AniVault.Playback;

public sealed record OfflineEpisode(string Title, int? Number, string Path, int? Height = null)
{
    public override string ToString() => Title;
}

public sealed record OfflineSeason(string? Folder, IReadOnlyList<OfflineEpisode> Episodes);
public sealed record PlaybackCacheProgress(int Finished, int Total, string Episode);
public sealed record PlaybackCacheResult(int Saved, int AlreadySaved, int Unavailable);

public interface IPlaybackCache
{
    Task<OfflineSeason> LoadAsync(int mediaId);
    Task<IReadOnlyList<int>> ProbeQualitiesAsync(NativePlaybackQueue queue, CancellationToken cancellationToken);
    Task<PlaybackCacheResult> DownloadAsync(int mediaId, string destination, NativePlaybackQueue queue,
        IProgress<PlaybackCacheProgress> progress, CancellationToken cancellationToken, int? height = null);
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
            var pointer = GetPointer(mediaId);
            if (!File.Exists(pointer) || new FileInfo(pointer).Length > 16_384)
            {
                return new OfflineSeason(null, []);
            }

            var folder = Path.GetFullPath(await File.ReadAllTextAsync(pointer), paths.DataDirectory!);
            if (new Uri(folder).IsUnc || !Directory.Exists(folder))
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
            .SelectMany(entry => entry.Lines.Take(3)).Select(line => line.Stream).Distinct();
        var results = await Task.WhenAll(streams.Select(stream => ProbeLineAsync(client, stream, deadline.Token))).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return results.SelectMany(heights => heights).Distinct().OrderDescending().ToArray();
    }

    private async Task<IReadOnlyList<int>> ProbeLineAsync(HttpClient client, PlaybackStream stream, CancellationToken ct)
    {
        try
        {
            var address = await catalog.ResolveStreamAsync(stream, ct).ConfigureAwait(false);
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
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
                                   or JsonException or RegexMatchTimeoutException or OperationCanceledException)
        {
            return [];
        }
    }

    public async Task<PlaybackCacheResult> DownloadAsync(int mediaId, string destination, NativePlaybackQueue queue,
        IProgress<PlaybackCacheProgress> progress, CancellationToken cancellationToken, int? height = null)
    {
        await _downloadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await DownloadCoreAsync(mediaId, destination, queue, progress, height, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _downloadGate.Release();
        }
    }

    private async Task<PlaybackCacheResult> DownloadCoreAsync(int mediaId, string destination, NativePlaybackQueue queue,
        IProgress<PlaybackCacheProgress> progress, int? height, CancellationToken ct)
    {
        if (!await catalog.IsEnabledAsync().ConfigureAwait(false))
        {
            return new(0, 0, queue.Entries.Count);
        }

        var suffix = height is > 0 ? FormattableString.Invariant($"-{height}p") : string.Empty;
        var folder = Path.Combine(Path.GetFullPath(destination), GetFolderName(queue.Title, mediaId) + suffix);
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
        var numbers = queue.Entries.GroupBy(entry => entry.Episode.Number).ToDictionary(group => group.Key ?? 0, group => group.Count());
        for (var i = 0; i < queue.Entries.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var entry = queue.Entries[i];
            progress.Report(new(i, queue.Entries.Count, entry.DisplayTitle));
            var slot = entry.Episode.Number is > 0 and var number && numbers[number] == 1
                ? FormattableString.Invariant($"episode-n{number:000000}")
                : FormattableString.Invariant($"episode-i{i + 1:000000}");
            var target = Path.Combine(folder, slot);
            if (ReadEpisode(target) is not null)
            {
                existing++;
            }
            else if (!await catalog.IsEnabledAsync().ConfigureAwait(false))
            {
                unavailable += queue.Entries.Count - i;
                break;
            }
            else if (!Directory.Exists(target) && await DownloadEpisodeAsync(client, entry, target, height, ct).ConfigureAwait(false))
            {
                saved++;
            }
            else
            {
                unavailable++;
            }

            if (!registered && saved + existing > 0)
            {
                await RegisterFolderAsync(mediaId, folder, CancellationToken.None).ConfigureAwait(false);
                registered = true;
            }
        }
        progress.Report(new(queue.Entries.Count, queue.Entries.Count, string.Empty));
        return new(saved, existing, unavailable);
    }

    private async Task<bool> DownloadEpisodeAsync(HttpClient client, NativePlaybackEntry entry, string target, int? height,
        CancellationToken ct)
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
                if (extension == ".m3u8")
                {
                    actualHeight = await SaveHlsAsync(client, address, line.Stream, temporary, name, height, token).ConfigureAwait(false);
                }
                else
                {
                    await SaveAssetAsync(client, address, line.Stream, Path.Combine(temporary, name), token).ConfigureAwait(false);
                }

                var index = new EpisodeIndex(entry.DisplayTitle, entry.Episode.Number, name, actualHeight);
                await File.WriteAllTextAsync(Path.Combine(temporary, "episode.json"), JsonSerializer.Serialize(index), token)
                    .ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                Directory.Move(temporary, target);
                return true;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is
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
        int? height, CancellationToken ct)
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
            foreach (var file in plan.Files)
            {
                await SaveAssetAsync(client, file.Address, line, Path.Combine(folder, file.Name), ct).ConfigureAwait(false);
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
        CancellationToken ct)
    {
        using var response = await OpenAsync(client, address, line, ct).ConfigureAwait(false);
        if (response.Content.Headers.ContentType?.MediaType is "text/html" or "application/json" || response.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidDataException("The resource was not a complete media file.");
        }

        await using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024, useAsync: true);
        await response.Content.CopyToAsync(output, ct).ConfigureAwait(false);
        if (output.Length == 0 || response.Content.Headers.ContentLength is { } expected && output.Length != expected)
        {
            throw new InvalidDataException("Incomplete media file.");
        }
    }

    private static async Task<HttpResponseMessage> OpenAsync(HttpClient client, Uri address, PlaybackStream line, CancellationToken ct)
    {
        for (var redirects = 0; redirects < 6; redirects++)
        {
            if (PlaybackCatalog.TryHttpsUrl(address.AbsoluteUri) is null)
            {
                break;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, address);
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

    private string GetPointer(int mediaId) =>
        Path.Combine(paths.CacheDirectory, "OfflinePlayback", mediaId.ToString(CultureInfo.InvariantCulture) + ".txt");

    private async Task RegisterFolderAsync(int mediaId, string folder, CancellationToken ct)
    {
        var pointer = GetPointer(mediaId);
        Directory.CreateDirectory(Path.GetDirectoryName(pointer)!);
        var temporary = $"{pointer}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, Path.GetRelativePath(paths.DataDirectory!, folder), ct).ConfigureAwait(false);
            File.Move(temporary, pointer, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static string GetFolderName(string title, int mediaId)
    {
        var name = string.Concat(title.Where(c => !char.IsControl(c) && !Path.GetInvalidFileNameChars().Contains(c)).Take(72)).Trim(' ', '.');
        return FormattableString.Invariant($"AniVault-{mediaId}-{name}");
    }
}
