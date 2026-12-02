using System.Windows;
using AniVault.ViewModels;
using AniVault.Views;
using Microsoft.Win32;

namespace AniVault.Playback;

public interface ISeasonDownloadLauncher
{
    void Open(PlaybackViewModel model);
    void Close(PlaybackViewModel model);
    string? PickFolder(string title, string? initialDirectory);
}

public sealed class SeasonDownloadLauncher : ISeasonDownloadLauncher
{
    private SeasonDownloadWindow? _window;

    public void Open(PlaybackViewModel model)
    {
        if (_window?.DataContext == model)
        {
            if (_window.WindowState == WindowState.Minimized)
            {
                _window.WindowState = WindowState.Normal;
            }
            _window.Activate();
            return;
        }

        _window?.Close();
        var window = new SeasonDownloadWindow
        {
            DataContext = model,
            Owner = Application.Current.MainWindow,
        };
        _window = window;
        window.Closed += (_, _) =>
        {
            model.CancelSeasonDownloadCommand.Execute(null);
            _window = null;
        };
        window.Show();
    }

    public void Close(PlaybackViewModel model)
    {
        if (_window?.DataContext == model)
        {
            _window.Close();
        }
    }

    public string? PickFolder(string title, string? initialDirectory)
    {
        var dialog = new OpenFolderDialog { Title = title, InitialDirectory = initialDirectory ?? string.Empty };
        return _window is { } owner && dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
    }
}
