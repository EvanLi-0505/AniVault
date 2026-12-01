using System.Windows;
using System.Windows.Controls;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
    }

    private async void SavePlaybackKey(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel settings)
        {
            var save = settings.Playback.SaveYouTubeKeyCommand.ExecuteAsync(PlaybackKey.Password);
            PlaybackKey.Clear();
            await save;
        }
    }
}
