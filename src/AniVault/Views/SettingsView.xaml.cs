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

    private async void LogPaneLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel settings)
        {
            await settings.Logs.LoadAsync();
        }
    }
}
