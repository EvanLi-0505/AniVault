using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class SettingsView : UserControl
{
    private const double CompactNavigationWidth = 1080;
    private static readonly DependencyPropertyKey UsesCompactNavigationPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(UsesCompactNavigation), typeof(bool), typeof(SettingsView), new PropertyMetadata(false));

    public static readonly DependencyProperty UsesCompactNavigationProperty = UsesCompactNavigationPropertyKey.DependencyProperty;

    public bool UsesCompactNavigation => (bool)GetValue(UsesCompactNavigationProperty);

    public SettingsView()
    {
        InitializeComponent();
    }

    private void OnLayoutSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = e.NewSize.Width < CompactNavigationWidth;
        if (compact == UsesCompactNavigation)
        {
            return;
        }

        var oldNavigation = SettingsTabs.Template?.FindName(compact ? "SettingsSidebar" : "CompactNavigation", SettingsTabs);
        var restoreFocus = oldNavigation is FrameworkElement { IsKeyboardFocusWithin: true };
        SetValue(UsesCompactNavigationPropertyKey, compact);
        if (restoreFocus)
        {
            _ = Dispatcher.InvokeAsync(() =>
            {
                if (compact == UsesCompactNavigation)
                {
                    var target = compact ? SettingsTabs.Template?.FindName("CompactCategoryPicker", SettingsTabs)
                        : SettingsTabs.SelectedItem;
                    (target as UIElement)?.Focus();
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private async void LogPaneLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsViewModel settings)
        {
            await settings.Logs.LoadAsync();
        }
    }

    private void OnSettingsBack(object sender, RoutedEventArgs e)
    {
        if (SettingsTabs.SelectedItem == SourcesTab && DataContext is SettingsViewModel { Playback.IsEditing: true } settings)
        {
            if (!settings.Playback.IsBusy)
            {
                settings.Playback.CloseEditorCommand.Execute(null);
            }
            return;
        }

        if (Window.GetWindow(this)?.DataContext is ShellViewModel shell)
        {
            shell.CloseSettingsCommand.Execute(null);
        }
    }
}
