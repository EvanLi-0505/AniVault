using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AniVault.Controls;
using AniVault.Models;
using AniVault.Services;
using AniVault.ViewModels;
using AniVault.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace AniVault;

/// <summary>
/// The <c>ANIVAULT_SMOKE=1</c> dev/CI aid: visits every page, toggles theme and language, and
/// load-and-closes every modal window, so a broken page, binding, or window template surfaces
/// in the log without any clicking. Kept in its own file — it is test tooling, not part of the
/// app's real startup path (see <c>App.xaml.cs</c> for that).
/// </summary>
public partial class App
{
    /// <summary>
    /// Visits every sidebar page in both languages, exercises the theme swap, opens
    /// a media detail page if one exists, then load-and-closes each modal window in turn.
    /// </summary>
    private async Task RunNavigationSmokeTestAsync(MainWindow shell)
    {
        var viewModel = (ShellViewModel)shell.DataContext;
        foreach (var item in viewModel.NavItems.ToList())
        {
            viewModel.NavigatePageCommand.Execute(item.Key);
            await Task.Delay(350);
            _logger!.LogInformation("Smoke: visited '{Page}'.", item.Label);
        }

        // Exercise the runtime theme swap.
        var themes = _services!.GetRequiredService<IThemeService>();
        await themes.SetThemeAsync(AppTheme.Light);
        await Task.Delay(300);
        await themes.SetThemeAsync(AppTheme.Dark);
        _logger!.LogInformation("Smoke: toggled theme.");
        await SmokeSettingsAsync(shell, viewModel);

        // Exercise the runtime language swap, then restore the starting language.
        var loc = _services!.GetRequiredService<LocalizationService>();
        var originalLanguage = loc.Current;
        await loc.SetLanguageAsync(originalLanguage == AppLanguage.Chinese ? AppLanguage.English : AppLanguage.Chinese);
        await Task.Delay(200);
        foreach (var item in viewModel.NavItems.ToList())
        {
            viewModel.NavigatePageCommand.Execute(item.Key);
            await Task.Delay(120);
        }

        _logger!.LogInformation("Smoke: visited every page in {Language}.", loc.Current);
        await SmokeSettingsAsync(shell, viewModel);
        viewModel.CloseSettingsCommand.Execute(null);
        await loc.SetLanguageAsync(originalLanguage);

        var anime = viewModel.LibraryCategories.Single(category => category.Type == MediaType.Anime);
        viewModel.NavigateLibraryCategoryCommand.Execute(anime);
        viewModel.NavigatePageCommand.Execute("Search");
        viewModel.NavigateLibraryCategoryCommand.Execute(anime);
        if (viewModel.CurrentViewModel is LibraryViewModel { IsLibraryPage: true } && anime.IsSelected)
        {
            _logger!.LogInformation("Smoke: selected the existing Anime category from Search.");
        }
        else
        {
            _logger!.LogError("Smoke: selecting the existing Anime category did not leave Search.");
        }

        viewModel.NavigateToStart();
        if (viewModel.CurrentViewModel is HomeViewModel home)
        {
            home.OpenAnimeScheduleCommand.Execute(null);
            await Task.Delay(350);
            if (viewModel.CurrentViewModel is AnimeScheduleViewModel schedule && !string.IsNullOrWhiteSpace(schedule.SnapshotLabel))
            {
                schedule.ShowPremieresCommand.Execute(null);
                await Task.Delay(120);
                schedule.ShowWeekCommand.Execute(null);
                schedule.NextWeekCommand.Execute(null);
                await Task.Delay(120);
                _logger!.LogInformation("Smoke: browsed the offline anime schedule and premieres.");
                schedule.GoBackCommand.Execute(null);
            }
            else
            {
                _logger!.LogError("Smoke: the anime schedule did not load its offline snapshot.");
            }
        }

        // Also open a media detail page if the library has any items.
        var nav = _services!.GetRequiredService<INavigationService>();
        var media = await _services!.GetRequiredService<IMediaService>().GetRecentlyAddedAsync(1);
        if (media.Count > 0)
        {
            nav.NavigateToDetail<MediaDetailViewModel>(vm =>
            {
                vm.MediaId = media[0].Id;
                vm.AllowPresetLookup = false;
            });
            await Task.Delay(600);
            _logger!.LogInformation("Smoke: opened detail for media {Id}.", media[0].Id);
            if (viewModel.CurrentViewModel is MediaDetailViewModel detail && detail.Playback.SourceChoices.Count > 1)
            {
                await SmokeShowWindowAsync("Playback source picker", () =>
                    new PlaybackSourcePickerWindow(detail.Playback.SourceChoices, detail.Playback.SourcePreference) { Owner = shell });
            }
            var review = await _services!.GetRequiredService<IMediaReviewService>().GetAsync(media[0].Id);
            if (review is not null)
            {
                await SmokeShowWindowAsync("My review", () =>
                {
                    var vm = _services!.GetRequiredService<MediaReviewViewModel>();
                    vm.Initialize(review);
                    return new MediaReviewWindow { DataContext = vm, Owner = shell };
                });
            }
        }

        // Load-and-close each modal window so a broken window template surfaces in the log
        // (the page tour above never opens these).
        await SmokeShowWindowAsync("Add-media editor", () =>
        {
            var vm = _services!.GetRequiredService<MediaEditorViewModel>();
            _ = vm.InitializeForNewAsync(MediaType.Anime);
            return new MediaEditorWindow { DataContext = vm, Owner = shell };
        });
        await SmokeShowWindowAsync("Online search", () =>
        {
            var vm = _services!.GetRequiredService<OnlineSearchViewModel>();
            _ = vm.InitializeAsync(MediaType.Anime);
            return new OnlineSearchWindow { DataContext = vm, Owner = shell };
        });
        await SmokeShowWindowAsync("First-run", () =>
            new FirstRunWindow { DataContext = _services!.GetRequiredService<FirstRunViewModel>(), Owner = shell });
        await SmokeShowWindowAsync("Custom provider", () =>
        {
            var vm = _services!.GetRequiredService<CustomProviderViewModel>();
            _ = vm.LoadAsync();
            return new CustomProviderWindow { DataContext = vm, Owner = shell };
        });
        await SmokeShowWindowAsync("Rating questionnaire", () => new RatingCalculatorWindow
        {
            DataContext = _services!.GetRequiredService<RatingCalculatorViewModel>(),
            Owner = shell,
        });
        await SmokeShowWindowAsync("Rating rubric", () => new RatingGuideWindow { Owner = shell });
        await SmokeShowWindowAsync("Episode downloads", () =>
        {
            var vm = _services!.GetRequiredService<PlaybackViewModel>();
            vm.Enabled = true;
            return new SeasonDownloadWindow { DataContext = vm, Owner = shell };
        });
        await SmokeShowWindowAsync("Compress artwork", () =>
        {
            var vm = _services!.GetRequiredService<CompressArtworkViewModel>();
            _ = vm.LoadAsync();
            return new CompressArtworkWindow { DataContext = vm, Owner = shell };
        });

        // Exercise the themed Calendar / DatePicker drop-down templates in all three display modes.
        await SmokeShowWindowAsync("Calendar", () =>
        {
            var calendar = new System.Windows.Controls.Calendar { SelectedDate = DateTime.Today };
            var window = new Window { Content = calendar, Owner = shell, Width = 300, Height = 300 };
            window.Loaded += async (_, _) =>
            {
                foreach (var mode in new[]
                {
                    System.Windows.Controls.CalendarMode.Year,
                    System.Windows.Controls.CalendarMode.Decade,
                    System.Windows.Controls.CalendarMode.Month,
                })
                {
                    calendar.DisplayMode = mode;
                    await Task.Delay(60);
                }
            };
            return window;
        });

        _logger!.LogInformation("Smoke test complete.");
        Shutdown();
    }

    private async Task SmokeSettingsAsync(MainWindow shell, ShellViewModel shellViewModel)
    {
        if (shellViewModel.CurrentViewModel is not SettingsViewModel settings
            || FindVisual<SettingsView>(shell) is not { } settingsView
            || settingsView.FindName("SettingsTabs") is not TabControl tabs
            || tabs.Items.Count != 7)
        {
            _logger!.LogError("Smoke: settings navigation did not show seven pages.");
            return;
        }
        var danmakuPreviewVisited = false;
        for (var section = 0; section < tabs.Items.Count; section++)
        {
            tabs.SelectedIndex = section;
            await Task.Delay(60);
            if (FindVisual<SettingsDanmakuView>(tabs) is { } danmaku
                && FindVisual<DanmakuOverlay>(danmaku) is { IsVisible: true })
            {
                danmakuPreviewVisited = true;
            }
            if (settingsView.FindName("LogPreview") is TextBox { IsVisible: true } preview)
            {
                await SmokeLogViewerAsync(settingsView, settings.Logs, preview);
            }
            if (FindVisual<PlaybackSourcesView>(tabs) is { DataContext: PlaybackSettingsViewModel playback } sources
                && playback.VisibleCards.FirstOrDefault() is { } source)
            {
                SmokeSourceIcons(sources, playback);
                if (sources.FindName("AnimeFlowDirectoryPanel") is Expander directory
                    && sources.FindName("AnimeFlowImportButton") is Button import)
                {
                    directory.IsExpanded = true;
                    await Task.Delay(40);
                    if (import.IsVisible && !import.IsEnabled && playback.AnimeFlowRows.Count == 0)
                    {
                        _logger!.LogInformation("Smoke: anime source directory waits for a manual selection.");
                    }
                    else
                    {
                        _logger!.LogError("Smoke: the anime source directory did not open with an empty selection.");
                    }
                    directory.IsExpanded = false;
                }
                playback.OpenEditorCommand.Execute(source);
                await Task.Delay(60);
                if (playback.IsEditing)
                {
                    playback.CloseEditorCommand.Execute(null);
                    _logger!.LogInformation("Smoke: opened and returned from the source editor.");
                }
                else
                {
                    _logger!.LogError("Smoke: source editor did not open.");
                }
            }
        }
        if (settings.Playback.VisibleCards.Count == 0)
        {
            _logger!.LogError("Smoke: settings did not load the existing source cards.");
        }
        if (danmakuPreviewVisited)
        {
            _logger!.LogInformation("Smoke: opened the danmaku settings preview.");
        }
        else
        {
            _logger!.LogError("Smoke: the danmaku settings preview did not display.");
        }
        await SmokeCompactSettingsAsync(shell, settingsView, tabs);
        _logger!.LogInformation("Smoke: visited all seven settings sections.");
    }

    private async Task SmokeCompactSettingsAsync(MainWindow shell, SettingsView view, TabControl tabs)
    {
        if (view.FindName("ThirdPartyNotices") is Expander notices)
        {
            notices.IsExpanded = true;
            await Task.Delay(50);
            if (FindVisual<TextBox>(notices)?.Text.Contains("LibVLCSharp", StringComparison.Ordinal) == true)
            {
                _logger!.LogInformation("Smoke: read the embedded third-party notices.");
            }
            else
            {
                _logger!.LogError("Smoke: the third-party notices did not display.");
            }
            notices.IsExpanded = false;
        }

        var originalWidth = shell.Width;
        var originalSection = tabs.SelectedIndex;
        try
        {
            shell.SetCurrentValue(Window.WidthProperty, 1000d);
            await Task.Delay(100);
            if (!view.UsesCompactNavigation
                || tabs.Template.FindName("CompactCategoryPicker", tabs) is not ComboBox { IsVisible: true } picker
                || picker.SelectedIndex != originalSection)
            {
                _logger!.LogError("Smoke: compact settings lost the selected section.");
                return;
            }
            picker.SetCurrentValue(ComboBox.SelectedIndexProperty, 2);
            var selected = tabs.SelectedIndex == 2;
            if (view.DataContext is SettingsViewModel settings && settings.Playback.VisibleCards.FirstOrDefault() is { } row
                && tabs.Template.FindName("CompactSettingsBack", tabs) is Button back)
            {
                settings.Playback.OpenEditorCommand.Execute(row);
                var editorOpened = settings.Playback.IsEditing;
                back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (!editorOpened || settings.Playback.IsEditing || !view.IsLoaded)
                {
                    _logger!.LogError("Smoke: settings back did not return to the playback source list.");
                }
            }
            shell.SetCurrentValue(Window.WidthProperty, 1280d);
            await Task.Delay(100);
            if (selected && !view.UsesCompactNavigation && tabs.SelectedIndex == 2)
            {
                _logger!.LogInformation("Smoke: kept the selected settings category across layout changes at {Scale:P0} DPI scaling.",
                    VisualTreeHelper.GetDpi(view).DpiScaleX);
            }
            else
            {
                _logger!.LogError("Smoke: compact settings could not switch and retain a category.");
            }
        }
        finally
        {
            shell.SetCurrentValue(Window.WidthProperty, originalWidth);
            tabs.SelectedIndex = originalSection;
        }
    }

    private void SmokeSourceIcons(PlaybackSourcesView sources, PlaybackSettingsViewModel playback)
    {
        var fallback = playback.VisibleCards.FirstOrDefault(row => row.Icon.Image is null);
        if (fallback is not null && FindVisual<TextBlock>(sources, text =>
            text.IsVisible && ReferenceEquals(text.DataContext, fallback.Icon) && text.Text == fallback.Icon.Initial) is null)
        {
            _logger!.LogError("Smoke: the fallback source initial did not appear.");
        }

        var icons = playback.VisibleCards.Where(row => row.Icon.Image is not null).ToArray();
        if (icons.Length > 0)
        {
            var displayed = icons.Count(row => FindVisual<Image>(sources, image =>
                image.IsVisible && ReferenceEquals(image.DataContext, row.Icon) && ReferenceEquals(image.Source, row.Icon.Image)) is not null);
            if (displayed == icons.Length)
            {
                _logger!.LogInformation("Smoke: displayed {Count} source card icons.", displayed);
            }
            else
            {
                _logger!.LogError("Smoke: displayed {Count} of {Total} source card icons.", displayed, icons.Length);
            }
        }
    }

    private async Task SmokeLogViewerAsync(SettingsView view, SettingsLogsViewModel logs, TextBox preview)
    {
        if (view.FindName("LogLevelFilter") is not ComboBox level || view.FindName("LogKeywordFilter") is not SearchBox search)
        {
            _logger!.LogError("Smoke: log filter controls did not load.");
            return;
        }

        await logs.LoadAsync();
        search.SetCurrentValue(SearchBox.TextProperty, "MAIN WINDOW SHOWN");
        level.SetCurrentValue(ComboBox.SelectedValueProperty, LogLevel.Information);
        var displayed = preview.Text.Contains("Main window shown.", StringComparison.Ordinal)
            && logs.Keyword == "MAIN WINDOW SHOWN" && logs.Level == LogLevel.Information;
        level.SetCurrentValue(ComboBox.SelectedValueProperty, LogLevel.Error);
        var hidden = preview.Text.Length == 0 && logs.Level == LogLevel.Error;
        if (displayed && hidden)
        {
            _logger!.LogInformation("Smoke: viewed and filtered local logs using both controls.");
        }
        else
        {
            _logger!.LogError("Smoke: local log search or severity filter did not update the preview.");
        }
    }

    private static T? FindVisual<T>(DependencyObject root, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        if (root is T match && (predicate is null || predicate(match)))
        {
            return match;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (FindVisual(VisualTreeHelper.GetChild(root, i), predicate) is { } child)
            {
                return child;
            }
        }
        return null;
    }

    private async Task SmokeShowWindowAsync(string name, Func<Window> create)
    {
        try
        {
            var window = create();
            window.ShowInTaskbar = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -10000;
            window.Show();
            await Task.Delay(250);
            window.Close();
            _logger!.LogInformation("Smoke: opened '{Window}'.", name);
        }
        catch (Exception ex)
        {
            _logger!.LogError(ex, "Smoke: window '{Window}' failed to open.", name);
        }
    }
}
