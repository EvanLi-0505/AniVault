using System.Windows;

namespace AniVault.Views;

public partial class SeasonDownloadWindow : Window
{
    public SeasonDownloadWindow() => InitializeComponent();

    private void CloseClicked(object sender, RoutedEventArgs e) => Close();
}
