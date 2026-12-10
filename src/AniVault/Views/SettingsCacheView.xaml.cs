using System.Windows;
using System.Windows.Controls;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class SettingsCacheView : UserControl
{
    public SettingsCacheView() => InitializeComponent();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsCacheViewModel model && model.RefreshCommand.CanExecute(null))
        {
            await model.RefreshCommand.ExecuteAsync(null);
        }
    }
}
