using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using AniVault.Models;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AniVault.ViewModels;

/// <summary>Owns the sidebar selection and hosts the current page.</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly INavigationService _navigation;
    private readonly LocalizationService _loc;
    private LibraryCategoryItem? _selectedLibraryCategory;
    private bool _restoringNavSelection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSettingsPage))]
    private ViewModelBase? _currentViewModel;
    [ObservableProperty] private NavItem? _selectedNavItem;
    [ObservableProperty] private bool _isLibraryExpanded;
    [ObservableProperty] private bool _isRefreshingPage;

    public ShellViewModel(INavigationService navigation, LocalizationService localization)
    {
        _navigation = navigation;
        _loc = localization;
        _navigation.CurrentViewModelChanged += () => CurrentViewModel = _navigation.CurrentViewModel;
        NavItems = new ObservableCollection<NavItem>(BuildNavItems());
        RebuildLibraryCategories(MediaType.Anime);
        localization.LanguageChanged += OnLanguageChanged;
    }

    public ObservableCollection<NavItem> NavItems { get; }
    public IEnumerable<NavItem> MainNavItems => NavItems.Where(item => item.Key != "Settings");
    public NavItem SettingsNavItem => NavItems.First(item => item.Key == "Settings");
    public ObservableCollection<LibraryCategoryItem> LibraryCategories { get; } = new();
    public string AppName => _loc.Text("App.Name");
    public string AppTagline => _loc.Text("App.Tagline");
    public bool IsSettingsPage => CurrentViewModel is SettingsViewModel;

    public void NavigateToStart() => NavigatePage("Home");

    partial void OnSelectedNavItemChanged(NavItem? oldValue, NavItem? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.IsSelected = false;
        }

        if (newValue is not null)
        {
            newValue.IsSelected = true;
            if (!_restoringNavSelection)
            {
                newValue.Navigate(_navigation);
            }
        }
    }

    [RelayCommand]
    private void NavigateLibraryCategory(LibraryCategoryItem category)
    {
        if (_selectedLibraryCategory == category && CurrentViewModel is LibraryViewModel { IsLibraryPage: true })
        {
            return;
        }

        if (_selectedLibraryCategory is not null)
        {
            _selectedLibraryCategory.IsSelected = false;
        }
        _selectedLibraryCategory = category;
        category.IsSelected = true;

        if (SelectedNavItem?.IsLibrary == true)
        {
            NavigateLibrary(_navigation);
        }
        else
        {
            NavigatePage("Library");
        }
    }

    [RelayCommand]
    private void NavigateSidebar(NavItem item)
    {
        if (item == SelectedNavItem && item.IsLibrary && CurrentViewModel is LibraryViewModel { IsLibraryPage: true })
        {
            IsLibraryExpanded = !IsLibraryExpanded;
            return;
        }

        NavigatePage(item.Key);
    }

    [RelayCommand]
    private void NavigatePage(string key)
    {
        if (key == "Settings")
        {
            if (!IsSettingsPage)
            {
                _navigation.NavigateToDetail<SettingsViewModel>();
            }
            return;
        }

        var item = NavItems.FirstOrDefault(i => i.Key == key);
        if (item is null)
        {
            return;
        }

        if (SelectedNavItem == item)
        {
            if (!_navigation.CanGoBack && CurrentViewModel is not null)
            {
                _ = RefreshSelectedPageAsync();
            }
            else
            {
                item.Navigate(_navigation);
            }
        }
        else
        {
            SelectedNavItem = item;
        }
    }

    [RelayCommand]
    private void CloseSettings()
    {
        if (IsSettingsPage)
        {
            _navigation.GoBack();
            if (IsSettingsPage)
            {
                NavigateToStart();
            }
        }
    }

    private async Task RefreshSelectedPageAsync()
    {
        if (IsRefreshingPage || CurrentViewModel?.IsBusy == true)
        {
            return;
        }

        IsRefreshingPage = true;
        try
        {
            await Task.WhenAll(_navigation.RefreshCurrentAsync(), Task.Delay(200));
        }
        finally
        {
            IsRefreshingPage = false;
        }
    }

    private void NavigateLibrary(INavigationService navigation)
    {
        IsLibraryExpanded = true;
        var current = CurrentViewModel as LibraryViewModel;
        var status = current is { IsLibraryPage: true } ? current.LibraryStatus : null;
        navigation.NavigateTo<LibraryViewModel>(vm => vm.ConfigureLibrary(_selectedLibraryCategory?.Type, status));
    }

    private void RebuildLibraryCategories(MediaType? selectedType)
    {
        LibraryCategories.Clear();
        foreach (var category in FilterPanelViewModel.CreateMediaTypeOptions(_loc))
        {
            LibraryCategories.Add(new LibraryCategoryItem(category.Value, category.Label));
        }
        _selectedLibraryCategory = LibraryCategories.First(category => category.Type == selectedType);
        _selectedLibraryCategory.IsSelected = true;
    }

    private void OnLanguageChanged()
    {
        var selectedKey = SelectedNavItem?.Key;
        RebuildLibraryCategories(_selectedLibraryCategory?.Type);

        NavItems.Clear();
        foreach (var item in BuildNavItems())
        {
            NavItems.Add(item);
        }

        OnPropertyChanged(nameof(AppName));
        OnPropertyChanged(nameof(AppTagline));
        OnPropertyChanged(nameof(MainNavItems));
        OnPropertyChanged(nameof(SettingsNavItem));
        if (IsSettingsPage && NavItems.FirstOrDefault(item => item.Key == selectedKey) is { } restored)
        {
            // Preserve the current settings tab and the original back stack during localization.
            _restoringNavSelection = true;
            SelectedNavItem = restored;
            _restoringNavSelection = false;
        }
        else if (selectedKey is not null)
        {
            NavigatePage(selectedKey);
        }
    }

    private IEnumerable<NavItem> BuildNavItems()
    {
        string L(string key) => _loc.Text(key);
        yield return new("Search", L("Nav.Search"), "\U0001F50D", nav => nav.NavigateTo<LibraryViewModel>(vm => vm.Configure(
            new LibraryPreset(L("Library.Preset.Search"), L("Library.Preset.SearchSub"), Kind: LibraryPageKind.Search))));
        yield return new("Home", L("Nav.Home"), "\U0001F3E0", nav => nav.NavigateTo<HomeViewModel>());
        yield return new("Library", L("Nav.Library"), "▤", NavigateLibrary);
        yield return new("Favorites", L("Nav.Favorites"), "❤", nav => nav.NavigateTo<LibraryViewModel>(vm => vm.Configure(
            new LibraryPreset(L("Library.Preset.Favorites"), L("Library.Preset.FavoritesSub"), FavoriteOnly: true))));
        yield return new("Liked", L("Nav.Liked"), "\U0001F44D", nav => nav.NavigateTo<LibraryViewModel>(vm => vm.Configure(
            new LibraryPreset(L("Library.Preset.Liked"), L("Library.Preset.LikedSub"), LikedOnly: true))));
        yield return new("Tags", L("Nav.Tags"), "\U0001F3F7", nav => nav.NavigateTo<TagsViewModel>());
        yield return new("Seasons", L("Nav.Seasons"), "\U0001F4C5", nav => nav.NavigateTo<SeasonsViewModel>());
        yield return new("Settings", L("Nav.Settings"), "⚙", nav => nav.NavigateToDetail<SettingsViewModel>());
    }
}

public sealed partial class LibraryCategoryItem(MediaType? type, string label) : ObservableObject
{
    [ObservableProperty] private bool _isSelected;
    public MediaType? Type { get; } = type;
    public string Label { get; } = label;
}
