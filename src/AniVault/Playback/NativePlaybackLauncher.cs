using System.Windows;
using AniVault.Views;

namespace AniVault.Playback;

public interface INativePlaybackLauncher
{
    Task<bool> OpenAsync(NativePlaybackQueue queue, PlaybackEpisode episode);
    void CloseOnline();
}

public sealed class NativePlaybackLauncher(IPlaybackCatalog catalog) : INativePlaybackLauncher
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
        var window = new NativePlayerWindow(queue, entry, catalog) { Owner = Application.Current.MainWindow };
        window.Closed += (_, _) => _window = null;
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
