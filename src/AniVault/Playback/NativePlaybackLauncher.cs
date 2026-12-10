using System.Diagnostics;
using AniVault.Views;
using AniVault.Services;
using Microsoft.Extensions.Logging;

namespace AniVault.Playback;

public interface INativePlaybackLauncher
{
    Task<bool> OpenAsync(NativePlaybackQueue queue, PlaybackEpisode episode);
    void CloseOnline();
}

public sealed class NativePlaybackLauncher(IPlaybackCatalog catalog, IPlaybackLauncher browser, ILogger<NativePlaybackLauncher> logger,
    IDanmakuSource? danmaku = null, IOnlinePrecache? precache = null, IDanmakuSettingsService? danmakuSettings = null)
    : INativePlaybackLauncher
{
    private NativePlayerWindow? _window;
    private readonly SemaphoreSlim _opening = new(1);
    private readonly Dictionary<NativePlayerWindow, long> _retiring = new();

    public async Task<bool> OpenAsync(NativePlaybackQueue queue, PlaybackEpisode episode)
    {
        if (!await _opening.WaitAsync(0))
        {
            return false;
        }
        try
        {
            return await OpenCoreAsync(queue, episode);
        }
        finally
        {
            _opening.Release();
        }
    }

    private async Task<bool> OpenCoreAsync(NativePlaybackQueue queue, PlaybackEpisode episode)
    {
        if (!queue.IsOffline && !await catalog.IsEnabledAsync())
        {
            return false;
        }

        var entry = queue.Entries.FirstOrDefault(entry => entry.Episode == episode);
        if (entry is null || entry.Lines.Count == 0)
        {
            return false;
        }

        if (_window is { } previous)
        {
            if (!await HideForHandoffAsync(previous))
            {
                return false;
            }
            try
            {
                await previous.WhenClosed.WaitAsync(TimeSpan.FromMilliseconds(750));
            }
            catch (TimeoutException)
            {
                logger.LogWarning("Opening with a fresh video surface while the hidden VLC window finishes closing.");
            }
            if (!queue.IsOffline && !await catalog.IsEnabledAsync())
            {
                return false;
            }
        }
        ShowWindow(queue, entry);
        return true;
    }

    private void ShowWindow(NativePlaybackQueue queue, NativePlaybackEntry entry, NativePlayerWindow? previous = null,
        NativePlaybackLine? line = null, Uri? uncachedAddress = null)
    {
        var window = new NativePlayerWindow(queue, entry, catalog, browser, logger, danmaku, precache, danmakuSettings)
        {
            RecoverPlaybackAsync = (current, nextEntry, nextLine, address, token) =>
                RecoverAsync(current, queue, nextEntry, nextLine, address, token),
        };
        if (previous is not null && line is not null)
        {
            window.RestorePlaybackState(previous, line, uncachedAddress);
        }
        window.Closing += (_, _) =>
        {
            if (_retiring.TryAdd(window, Stopwatch.GetTimestamp()))
            {
                _ = ObserveRetirementAsync(window);
            }
        };
        window.Closed += (_, _) =>
        {
            if (_retiring.Remove(window, out var started))
            {
                logger.LogInformation("Playback WindowRetirement completed in {ElapsedMs:F0} ms. Pending windows {Pending}.",
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds, _retiring.Count);
            }
            if (ReferenceEquals(_window, window))
            {
                _window = null;
            }
        };
        _window = window;
        window.Show();
    }

    private async Task ObserveRetirementAsync(NativePlayerWindow window)
    {
        try
        {
            await window.WhenClosed.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            if (_retiring.TryGetValue(window, out var started))
            {
                var oldest = _retiring.Values.Min();
                logger.LogWarning("Playback WindowRetirement waiting {ElapsedMs:F0} ms. Pending windows {Pending}, oldest {OldestMs:F0} ms.",
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds, _retiring.Count, Stopwatch.GetElapsedTime(oldest).TotalMilliseconds);
            }
        }
    }

    private async Task<bool> RecoverAsync(NativePlayerWindow previous, NativePlaybackQueue queue,
        NativePlaybackEntry entry, NativePlaybackLine line, Uri? uncachedAddress, CancellationToken token)
    {
        if (!ReferenceEquals(_window, previous) || !await _opening.WaitAsync(0))
        {
            return false;
        }
        try
        {
            if ((!queue.IsOffline && !await catalog.IsEnabledAsync()) || token.IsCancellationRequested ||
                !previous.IsVisible || previous.IsClosing)
            {
                return false;
            }
            if (!await HideForHandoffAsync(previous))
            {
                return false;
            }
            if (!queue.IsOffline && !await catalog.IsEnabledAsync())
            {
                return false;
            }
            ShowWindow(queue, entry, previous, line, uncachedAddress);
            return true;
        }
        finally
        {
            _opening.Release();
        }
    }

    private async Task<bool> HideForHandoffAsync(NativePlayerWindow previous)
    {
        previous.Close();
        try
        {
            await previous.WhenHidden.WaitAsync(TimeSpan.FromSeconds(2));
            return true;
        }
        catch (TimeoutException)
        {
            logger.LogWarning("Playback WindowRetirement timed out waiting for the old window to hide.");
            return false;
        }
    }

    public void CloseOnline()
    {
        if (_window is { IsOffline: false } window)
        {
            window.Close();
        }
    }
}
