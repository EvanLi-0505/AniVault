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
            try
            {
                await previous.WhenClosed.WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (TimeoutException)
            {
                logger.LogWarning("A new player was deferred while the previous VLC window was closing.");
                return false;
            }
            if (!queue.IsOffline && !await catalog.IsEnabledAsync())
            {
                return false;
            }
        }
        var window = new NativePlayerWindow(queue, entry, catalog, browser, logger, danmaku, precache);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, window))
            {
                _window = null;
            }
        };
        _window = window;
        window.Show();
        return true;
    }

    public void CloseOnline()
    {
        if (_window is { IsOffline: false } window)
        {
            window.Close();
        }
    }
}
