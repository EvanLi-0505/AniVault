using System.Windows;
using AniVault.Views;
using Microsoft.Extensions.Logging;

namespace AniVault.Playback;

public interface INativePlaybackLauncher
{
    Task<bool> OpenAsync(NativePlaybackQueue queue, PlaybackEpisode episode);
    void CloseOnline();
}

public sealed class NativePlaybackLauncher(IPlaybackCatalog catalog, ILogger<NativePlaybackLauncher> logger) : INativePlaybackLauncher
{
    private NativePlayerWindow? _window;

    public async Task<bool> OpenAsync(NativePlaybackQueue queue, PlaybackEpisode episode)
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

        _window?.Close();
        var shell = Application.Current.MainWindow;
        var window = new NativePlayerWindow(queue, entry, catalog, logger);
        WindowState? stateBeforeShellMinimized = null;
        void SyncMinimize(object? sender, EventArgs args)
        {
            if (shell.WindowState == WindowState.Minimized)
            {
                if (window.WindowState != WindowState.Minimized)
                {
                    stateBeforeShellMinimized = window.WindowState;
                    window.WindowState = WindowState.Minimized;
                }
            }
            else if (stateBeforeShellMinimized is { } previous)
            {
                stateBeforeShellMinimized = null;
                if (window.WindowState == WindowState.Minimized)
                {
                    window.WindowState = previous;
                }
            }
        }

        shell.StateChanged += SyncMinimize;
        window.Closed += (_, _) =>
        {
            shell.StateChanged -= SyncMinimize;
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
