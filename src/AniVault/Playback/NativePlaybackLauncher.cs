using AniVault.Views;
using Microsoft.Extensions.Logging;

namespace AniVault.Playback;

public interface INativePlaybackLauncher
{
    Task<bool> OpenAsync(NativePlaybackQueue queue, PlaybackEpisode episode);
    void CloseOnline();
}

public sealed class NativePlaybackLauncher(IPlaybackCatalog catalog, IPlaybackLauncher browser, ILogger<NativePlaybackLauncher> logger,
    IDanmakuSource? danmaku = null, IOnlinePrecache? precache = null)
    : INativePlaybackLauncher
{
    private NativePlayerWindow? _window;
    private readonly SemaphoreSlim _opening = new(1);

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
            previous.Close();
            await previous.WhenHidden;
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
        var window = new NativePlayerWindow(queue, entry, catalog, browser, logger, danmaku, precache)
        {
            RecoverPlaybackAsync = (current, nextEntry, nextLine, address) =>
                RecoverAsync(current, queue, nextEntry, nextLine, address),
        };
        if (previous is not null && line is not null)
        {
            window.RestorePlaybackState(previous, line, uncachedAddress);
        }
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, window))
            {
                _window = null;
            }
        };
        _window = window;
        window.Show();
    }

    private async Task<bool> RecoverAsync(NativePlayerWindow previous, NativePlaybackQueue queue,
        NativePlaybackEntry entry, NativePlaybackLine line, Uri? uncachedAddress)
    {
        if (!ReferenceEquals(_window, previous) || !await _opening.WaitAsync(0))
        {
            return false;
        }
        try
        {
            if ((!queue.IsOffline && !await catalog.IsEnabledAsync()) || !previous.IsVisible || previous.IsClosing)
            {
                return false;
            }
            previous.Close();
            await previous.WhenHidden;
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

    public void CloseOnline()
    {
        if (_window is { IsOffline: false } window)
        {
            window.Close();
        }
    }
}
