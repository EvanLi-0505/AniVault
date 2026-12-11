using System.Windows;
using System.Windows.Controls;
using AniVault.Playback;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class PlaybackSourcePickerWindow : Window
{
    internal PlaybackSourcePickerWindow(IReadOnlyList<PlaybackSourceChoice> choices, PlaybackSource? current)
    {
        InitializeComponent();
        DataContext = choices.Select(choice => choice with { IsCurrent = choice.Source == current }).ToArray();
    }

    internal PlaybackSource? SelectedSource { get; private set; }

    private void SourceClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PlaybackSourceChoice choice })
        {
            SelectedSource = choice.Source;
            DialogResult = true;
        }
    }
}
