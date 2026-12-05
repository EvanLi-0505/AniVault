using System.Windows;
using System.Windows.Controls;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class AnimeScheduleView : UserControl
{
    public AnimeScheduleView() => InitializeComponent();

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is AnimeScheduleViewModel viewModel)
        {
            viewModel.RefreshCommand.Cancel();
        }
    }
}
