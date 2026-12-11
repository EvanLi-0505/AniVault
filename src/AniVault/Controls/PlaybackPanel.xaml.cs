using System.Windows;
using System.Windows.Controls;
using AniVault.ViewModels;
using AniVault.Views;

namespace AniVault.Controls;

public partial class PlaybackPanel : UserControl
{
    public PlaybackPanel()
    {
        InitializeComponent();
        Unloaded += (_, _) =>
        {
            if (DataContext is PlaybackViewModel playback)
            {
                playback.ClosePlaybackPanel();
            }
        };
    }

    private void ChooseSource(object sender, RoutedEventArgs e)
    {
        if (DataContext is not PlaybackViewModel model || model.SourceChoices.Count == 0)
        {
            return;
        }
        var picker = new PlaybackSourcePickerWindow(model.SourceChoices, model.SourcePreference) { Owner = Window.GetWindow(this) };
        if (picker.ShowDialog() == true && picker.SelectedSource is { } source)
        {
            model.SourcePreference = source;
        }
    }
}
