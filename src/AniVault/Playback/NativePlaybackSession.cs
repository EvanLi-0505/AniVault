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

    public NativePlaybackSession(MediaPlayer player)
    {
        Player = player;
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
            MarkProgress();
        };
        player.Paused += (_, _) => _isPlaying = false;
        player.EndReached += (_, _) => _isPlaying = false;
        player.EncounteredError += (_, _) => _isPlaying = false;
    }

    public MediaPlayer Player { get; }
    public long Time => Math.Max(0, Interlocked.Read(ref _time));
    public long Length => Math.Max(0, Interlocked.Read(ref _length));
    public long LastProgress => Interlocked.Read(ref _lastProgress);
    public bool IsPlaying => _isPlaying;
    public bool IsSeekable => _seekable;

    private void MarkProgress() => Interlocked.Exchange(ref _lastProgress, System.Diagnostics.Stopwatch.GetTimestamp());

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

    public Task RetireAsync()
    {
        _retired.Cancel();
        var previous = _commands;
        return Task.Run(async () =>
        {
            await IgnoreFailureAsync(previous).ConfigureAwait(false);
            try
            {
                Player.Stop();
            }
            finally
            {
                Player.Dispose();
                _retired.Dispose();
            }
        });
    }

    private static async Task IgnoreFailureAsync(Task previous)
    {
        try { await previous.ConfigureAwait(false); }
        catch (Exception) { /* The owning window handles command errors. */ }
    }
}
