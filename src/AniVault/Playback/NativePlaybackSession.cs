using LibVLCSharp.Shared;

namespace AniVault.Playback;

/// <summary>Serializes native commands so a stalled stream cannot block the UI or race disposal.</summary>
internal sealed class NativePlaybackSession
{
    private readonly CancellationTokenSource _retired = new();
    private Task _commands = Task.CompletedTask;
    private long _time;
    private long _length;
    private long _lastProgress = System.Diagnostics.Stopwatch.GetTimestamp();
    private volatile bool _isPlaying;
    private volatile bool _seekable;

    public NativePlaybackSession(MediaPlayer player, IPrecachedMedia? cache = null, bool isAdaptive = false)
    {
        Player = player;
        Cache = cache;
        IsAdaptive = isAdaptive;
        player.TimeChanged += (_, args) =>
        {
            if (Interlocked.Exchange(ref _time, args.Time) != args.Time)
            {
                MarkProgress();
            }
        };
        player.LengthChanged += (_, args) => Interlocked.Exchange(ref _length, args.Length);
        player.SeekableChanged += (_, args) => _seekable = args.Seekable != 0;
        player.Playing += (_, _) =>
        {
            _isPlaying = true;
            Cache?.SetPaused(false);
            MarkProgress();
        };
        player.Paused += (_, _) => PauseInput();
        player.EndReached += (_, _) => PauseInput();
        player.EncounteredError += (_, _) => PauseInput();
    }

    private void PauseInput()
    {
        _isPlaying = false;
        Cache?.SetPaused(true);
    }

    public MediaPlayer Player { get; }
    public IPrecachedMedia? Cache { get; }
    public bool IsAdaptive { get; }
    public long Time => Math.Max(0, Interlocked.Read(ref _time));
    public long Length => Math.Max(0, Interlocked.Read(ref _length));
    public long LastProgress => Interlocked.Read(ref _lastProgress);
    public bool IsPlaying => _isPlaying;
    public bool IsSeekable => _seekable;

    private void MarkProgress() => Interlocked.Exchange(ref _lastProgress, System.Diagnostics.Stopwatch.GetTimestamp());

    // LibVLC can defer the TimeChanged event until playback resumes from a paused seek.
    public void Seek(long time)
    {
        Player.Time = time;
        Interlocked.Exchange(ref _time, time);
        MarkProgress();
    }

    // These methods are called from the owning window's dispatcher.
    public Task<T> InvokeAsync<T>(Func<MediaPlayer, T> action)
    {
        var previous = _commands;
        var token = _retired.Token;
        var next = Task.Run(async () =>
        {
            await IgnoreFailureAsync(previous).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            return action(Player);
        });
        _commands = next;
        return next;
    }

    public Task StopAsync()
    {
        _retired.Cancel();
        var previous = _commands;
        return Task.Run(async () =>
        {
            Cache?.Cancel();
            await IgnoreFailureAsync(previous).ConfigureAwait(false);
            Player.Stop();
        });
    }

    // Only after StopAsync has finished and the view has detached the native handle.
    public Task DisposeAsync() => Task.Run(() =>
    {
        try { Player.Dispose(); }
        finally
        {
            Cache?.Dispose();
            _retired.Dispose();
        }
    });

    private static async Task IgnoreFailureAsync(Task previous)
    {
        try { await previous.ConfigureAwait(false); }
        catch (Exception) { /* The owning window handles command errors. */ }
    }
}
