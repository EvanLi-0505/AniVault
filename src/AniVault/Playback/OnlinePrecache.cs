using System.Buffers;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using AniVault.Metadata;
using AniVault.Services;
using LibVLCSharp.Shared;

namespace AniVault.Playback;

public interface IOnlinePrecache
{
    Task<bool> IsEnabledAsync(CancellationToken ct);
    Task SetEnabledAsync(bool value, CancellationToken ct);
    Task<IPrecachedMedia?> OpenAsync(Uri address, PlaybackStream source, CancellationToken ct);
}

public interface IPrecachedMedia : IDisposable
{
    MediaInput Input { get; }
    long BytesReceived { get; }
    long TotalBytes => 0;
    long RangeRequests => 0;
    void SetPaused(bool paused);
    void Cancel();
}

public sealed class OnlinePrecache(IAppPathService paths, IHttpClientFactory clients, ISettingsService settings) : IOnlinePrecache
{
    internal const string SettingKey = "playback.onlinePrecache";
    internal const long MaxBytes = 768L * 1024 * 1024;
    internal const int BlockSize = 2 * 1024 * 1024;

    public Task<bool> IsEnabledAsync(CancellationToken ct) => settings.GetBoolAsync(SettingKey, false, ct);
    public Task SetEnabledAsync(bool value, CancellationToken ct) => settings.SetAsync(SettingKey, value.ToString(), ct);

    public async Task<IPrecachedMedia?> OpenAsync(Uri address, PlaybackStream source, CancellationToken ct)
    {
        if (Path.GetExtension(address.AbsolutePath).ToLowerInvariant() is not (".mp4" or ".webm" or ".mkv"))
        {
            return null;
        }

        var folder = Path.Combine(paths.DisposableCacheDirectory, LibraryCachePaths.OnlinePlayback);
        Directory.CreateDirectory(folder);
        var drive = new DriveInfo(Path.GetPathRoot(folder)!);
        var client = clients.CreateClient(PlaybackCache.ClientName);
        var transferred = false;
        try
        {
            using var response = await PlaybackCache.OpenAsync(client, address, source, ct,
                request => request.Headers.Range = new RangeHeaderValue(0, BlockSize - 1)).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.PartialContent
                || response.Content.Headers.ContentRange is not { From: 0, To: { } end, Length: { } length, Unit: "bytes" }
                || length is <= 0 or > MaxBytes || end != Math.Min(BlockSize, length) - 1
                || drive.AvailableFreeSpace < length + 128L * 1024 * 1024
                || response.Content.Headers.ContentType?.MediaType is "text/html" or "application/json")
            {
                return null;
            }

            var validator = response.Headers.ETag is { IsWeak: false } etag ? new RangeConditionHeaderValue(etag)
                : response.Content.Headers.LastModified is { } modified ? new RangeConditionHeaderValue(modified) : null;
            var file = new FileStream(Path.Combine(folder, $"{Guid.NewGuid():N}.media"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.Read, bufferSize: 1,
                FileOptions.Asynchronous | FileOptions.RandomAccess | FileOptions.DeleteOnClose);
            var input = new PrecachedMediaInput(file, client, response.RequestMessage?.RequestUri ?? address, source, length, validator);
            transferred = true;
            try
            {
                await input.PrimeAsync(response, ct).ConfigureAwait(false);
                return input;
            }
            catch
            {
                input.Dispose();
                throw;
            }
        }
        finally
        {
            if (!transferred)
            {
                client.Dispose();
            }
        }
    }
}

internal sealed class PrecachedMediaInput(
    FileStream file, HttpClient client, Uri address, PlaybackStream source, long length,
    RangeConditionHeaderValue? validator) : MediaInput, IPrecachedMedia
{
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _blocks = new(1);
    private readonly SemaphoreSlim _resume = new(0, 1);
    private readonly bool[] _ready = new bool[(int)((length + OnlinePrecache.BlockSize - 1) / OnlinePrecache.BlockSize)];
    private Task? _prefetch;
    private long _cursor;
    private long _bytesReceived;
    private long _rangeRequests;
    private volatile ProviderAccessException? _accessFailure;
    private volatile bool _paused;
    private int _disposed;
    public MediaInput Input => this;
    public long BytesReceived => Interlocked.Read(ref _bytesReceived);
    public long TotalBytes => length;
    public long RangeRequests => Interlocked.Read(ref _rangeRequests);
    internal ProviderAccessException? AccessFailure => _accessFailure;

    public async Task PrimeAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await WriteBlockAsync(response, 0, Math.Min(length, OnlinePrecache.BlockSize), ct).ConfigureAwait(false);
        Interlocked.Increment(ref _rangeRequests);
        _ready[0] = true;
        _prefetch = Task.Run(PrefetchAsync);
    }

    public void SetPaused(bool paused)
    {
        if (_paused == paused)
        {
            return;
        }
        _paused = paused;
        if (!paused && _resume.CurrentCount == 0)
        {
            _resume.Release();
        }
    }

    public void Cancel() => _stop.Cancel();

    public override bool Open(out ulong size)
    {
        _cursor = 0;
        size = (ulong)length;
        return !_stop.IsCancellationRequested;
    }

    public override bool Seek(ulong offset)
    {
        if (offset > (ulong)length || _stop.IsCancellationRequested)
        {
            return false;
        }
        _cursor = (long)offset;
        return true;
    }

    public override int Read(IntPtr buffer, uint requested)
    {
        var start = _cursor;
        if (start >= length || requested == 0)
        {
            return 0;
        }
        var count = (int)Math.Min(Math.Min(requested, 128 * 1024u), length - start);
        var block = (int)(start / OnlinePrecache.BlockSize);
        count = Math.Min(count, OnlinePrecache.BlockSize - (int)(start % OnlinePrecache.BlockSize));
        var rented = ArrayPool<byte>.Shared.Rent(count);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            FillBlockAsync(block, deadline.Token).GetAwaiter().GetResult();
            var read = RandomAccess.Read(file.SafeFileHandle, rented.AsSpan(0, count), start);
            Marshal.Copy(rented, 0, buffer, read);
            _cursor += read;
            return read;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or HttpRequestException)
        {
            return -1;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    public override void Close() { }

    private async Task PrefetchAsync()
    {
        var stop = _stop.Token;
        try
        {
            for (var block = 1; block < _ready.Length;)
            {
                while (_paused)
                {
                    await _resume.WaitAsync(stop).ConfigureAwait(false);
                }
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop);
                deadline.CancelAfter(TimeSpan.FromSeconds(12));
                if (await FillBlockAsync(block, deadline.Token, prefetch: true).ConfigureAwait(false))
                {
                    block++;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or HttpRequestException)
        {
            // The player's demand reads can still use the cached blocks or retry their own block.
        }
    }

    private async Task<bool> FillBlockAsync(int block, CancellationToken ct, bool prefetch = false)
    {
        await _blocks.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_ready[block])
            {
                return true;
            }
            if (prefetch && _paused)
            {
                return false;
            }
            if (_accessFailure is { } blocked)
            {
                throw new ProviderAccessException(blocked.StatusCode!.Value, blocked.RetryAt);
            }
            var start = (long)block * OnlinePrecache.BlockSize;
            var end = Math.Min(start + OnlinePrecache.BlockSize, length) - 1;
            Interlocked.Increment(ref _rangeRequests);
            using var response = await PlaybackCache.OpenAsync(client, address, source, ct, request =>
            {
                request.Headers.Range = new RangeHeaderValue(start, end);
                request.Headers.IfRange = validator;
            }).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.PartialContent
                || response.Content.Headers.ContentRange is not { } range
                || range.From != start || range.To != end || range.Length != length || range.Unit != "bytes"
                || response.Content.Headers.ContentType?.MediaType is "text/html" or "application/json")
            {
                throw new InvalidDataException("Unexpected media range response.");
            }
            await WriteBlockAsync(response, start, end - start + 1, ct).ConfigureAwait(false);
            _ready[block] = true;
            return true;
        }
        catch (ProviderAccessException ex)
        {
            _accessFailure = ex;
            throw;
        }
        finally
        {
            _blocks.Release();
        }
    }

    private async Task WriteBlockAsync(HttpResponseMessage response, long start, long count, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is { } expected && expected != count)
        {
            throw new InvalidDataException("Unexpected media block length.");
        }
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = ArrayPool<byte>.Shared.Rent(65_536);
        try
        {
            for (long written = 0; written < count;)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(65_536, count - written)), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new EndOfStreamException("Incomplete media range.");
                }
                Interlocked.Add(ref _bytesReceived, read);
                await RandomAccess.WriteAsync(file.SafeFileHandle, buffer.AsMemory(0, read), start + written, ct).ConfigureAwait(false);
                written += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Cancel();
            try { _prefetch?.GetAwaiter().GetResult(); }
            finally
            {
                file.Dispose();
                client.Dispose();
                _blocks.Dispose();
                _resume.Dispose();
                _stop.Dispose();
            }
        }
        base.Dispose(disposing);
    }
}
