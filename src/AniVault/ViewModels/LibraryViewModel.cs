using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AniVault.Models;
using AniVault.Services;
using AniVault.Services.Artwork;
using AniVault.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AniVault.ViewModels;

/// <summary>
/// Describes the scope and layout of a local media list.
/// </summary>
public sealed record LibraryPreset(
    string Title,
    string Subtitle,
    MediaType? MediaType = null,
    WatchStatus? Status = null,
    bool FavoriteOnly = false,
    bool LikedOnly = false,
    int? TagId = null,
    MediaSortField SortField = MediaSortField.UpdatedDate,
    bool SortDescending = true,
    LibraryPageKind Kind = LibraryPageKind.Collection,
    bool RatingOutdatedOnly = false);

public enum LibraryPageKind { Collection, Search, Library }

public sealed record LibraryStatusTab(string Label, string Icon, WatchStatus? Status = null, bool RatingOutdated = false);

/// <summary>
/// A browsable list of media with the shared filter + sort panel. Configured by a
/// <see cref="LibraryPreset"/>. Fully offline; every query goes through <see cref="IMediaQueryService"/>.
/// </summary>
public sealed partial class LibraryViewModel : ViewModelBase
{
    private readonly IMediaQueryService _queryService;
    private readonly IMediaService _mediaService;
    private readonly IMediaEditorService _editorService;
    private readonly IOnlineSearchService _onlineSearch;
    private readonly IRatingGuideService _ratingGuide;
    private readonly ISettingsService _settings;
    private readonly IDialogService _dialogService;
    private readonly IMediaCardFactory _cards;
    private readonly IArtworkService _artwork;
    private readonly INavigationService _navigation;
    private readonly ILocalizationService _loc;
    private readonly LibraryLayout _layout;
    private readonly ILogger<LibraryViewModel> _logger;

    private LibraryPreset _preset = new("Library", string.Empty);
    private CancellationTokenSource? _reloadCts;
    private List<Media> _pageSource = new();
    private bool _hasLoaded;

    // The page size CurrentPage was last counted in; see ApplyPage.
    private int _pageSize;

    [ObservableProperty] private string _title = "Library";
    [ObservableProperty] private string _subtitle = string.Empty;
    [ObservableProperty] private string _headerCountText = string.Empty;
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _canAdd;
    [ObservableProperty] private bool _showSeasonBrowser;
    [ObservableProperty] private bool _onlineSearchEnabled;
    [ObservableProperty] private string _addButtonText = "+ Add media";

    [ObservableProperty] private int _currentPage = 1;
    [ObservableProperty] private int _totalPages = 1;
    [ObservableProperty] private bool _pagingVisible;
    [ObservableProperty] private string _pageLabel = string.Empty;
    [ObservableProperty] private string _pageJumpText = string.Empty;

    [ObservableProperty] private LibraryStatusTab? _libraryStatus;

    public LibraryViewModel(
        IMediaQueryService queryService,
        IMediaService mediaService,
        IMediaEditorService editorService,
        IOnlineSearchService onlineSearch,
        IRatingGuideService ratingGuide,
        ISettingsService settings,
        IDialogService dialogService,
        IMediaCardFactory cards,
        IArtworkService artwork,
        INavigationService navigation,
        ILocalizationService loc,
        FilterPanelViewModel filters,
        LibraryLayout layout,
        ILogger<LibraryViewModel> logger)
    {
        _queryService = queryService;
        _mediaService = mediaService;
        _editorService = editorService;
        _onlineSearch = onlineSearch;
        _ratingGuide = ratingGuide;
        _settings = settings;
        _dialogService = dialogService;
        _cards = cards;
        _artwork = artwork;
        _navigation = navigation;
        _loc = loc;
        Filters = filters;
        _layout = layout;
        _pageSize = layout.PageSize;
        _logger = logger;

        LibraryStatuses =
        [
            new(_loc.Text("Library.AllTypes"), "☷"),
            new(_loc.Text("Status.Short.Planned"), "\U0001F4E5", WatchStatus.Planned),
            new(_loc.Text("Status.Short.Watching"), "▶", WatchStatus.Watching),
            new(_loc.Text("Status.Short.Completed"), "✓", WatchStatus.Completed),
            new(_loc.Text("Status.Short.Rewatching"), "↻", WatchStatus.Rewatching),
            new(_loc.Text("Status.Short.OnHold"), "⏸", WatchStatus.OnHold),
            new(_loc.Text("Status.Short.Dropped"), "✕", WatchStatus.Dropped),
            new(_loc.Text("Nav.RatingOutdated"), "⏳", RatingOutdated: true),
        ];

        Filters.Changed += (_, _) => ScheduleReload();
    }

    public FilterPanelViewModel Filters { get; }
    public IReadOnlyList<LibraryStatusTab> LibraryStatuses { get; }
    public bool IsSearchPage => _preset.Kind == LibraryPageKind.Search;
    public bool IsLibraryPage => _preset.Kind == LibraryPageKind.Library;
    public bool ShowOnlineSearch => IsSearchPage || IsLibraryPage;
    private MediaType? EffectiveMediaType => IsSearchPage ? Filters.MediaTypeChoice?.Value : _preset.MediaType;
    private bool RatingOutdatedOnly => _preset.RatingOutdatedOnly || LibraryStatus?.RatingOutdated == true;

    public ObservableCollection<MediaCardViewModel> Items { get; } = new();

    public string EmptyStateText => RatingOutdatedOnly
        ? _loc.Text("Library.EmptyRatingOutdated")
        : Filters.HasActiveFilters || LibraryStatus?.Status is not null
        ? _loc.Text("Library.EmptyFiltered")
        : EffectiveMediaType is { } t
            ? _loc.Format("Library.EmptyMediaTypeFormat", EnumDisplay.Label(t))
            : _loc.Text("Library.EmptyGeneric");

    /// <summary>
    /// The empty state's "+ Add" button. Only the three library pages can add (they know which
    /// kind of title to create); on a status / favourites / … page it would do nothing.
    /// </summary>
    public string EmptyActionText => CanAdd ? AddButtonText : string.Empty;

    /// <summary>Applies a preset. Call before navigating; the page reloads in LoadAsync.</summary>
    public void Configure(LibraryPreset preset)
    {
        _preset = preset;
        Title = preset.Title;
        Subtitle = preset.Subtitle;
        CanAdd = !IsSearchPage && preset.MediaType is not null;
        ShowSeasonBrowser = !IsLibraryPage && preset.MediaType == MediaType.Anime;
        AddButtonText = preset.MediaType is { } type
            ? _loc.Format("Library.AddFormat", EnumDisplay.Label(type))
            : _loc.Text("Library.AddGeneric");

        OnPropertyChanged(nameof(IsSearchPage));
        OnPropertyChanged(nameof(IsLibraryPage));
        OnPropertyChanged(nameof(ShowOnlineSearch));
        OnPropertyChanged(nameof(EmptyActionText));

        UpdateHeaderCount();

        Filters.BeginUpdate();
        Filters.Reset();
        Filters.SortField = preset.SortField;
        Filters.SortDescending = preset.SortDescending;
        Filters.Status = preset.Status;
        Filters.FavoriteOnly = preset.FavoriteOnly;
        Filters.LikedOnly = preset.LikedOnly;
        Filters.MediaTypeChoice = Filters.MediaTypeOptions[IsSearchPage ? 1 : 0];
        // LoadAsync() (called immediately after Configure by the navigation framework) does its
        // own explicit reload right away — EndUpdate()'s "fire Changed" would just schedule a
        // second, fully redundant reload ~200ms later via the debounced handler below.
        Filters.EndUpdateSilently();
    }

    /// <summary>Shorthand for the three library pages.</summary>
    public void SetMediaType(MediaType mediaType)
        => Configure(new LibraryPreset(
            _loc.Format("Library.TitleFormat", EnumDisplay.Label(mediaType)),
            _loc.Text("Library.DefaultSubtitle"),
            MediaType: mediaType));

    public void ConfigureLibrary(MediaType? type, LibraryStatusTab? previousStatus)
    {
        Configure(new LibraryPreset(_loc.Text("Nav.Library"),
            type is { } category ? EnumDisplay.Label(category) : _loc.Text("Library.AllTypes"),
            MediaType: type, Kind: LibraryPageKind.Library));
        LibraryStatus = LibraryStatuses.FirstOrDefault(tab => tab.Status == previousStatus?.Status &&
            tab.RatingOutdated == (previousStatus?.RatingOutdated == true)) ?? LibraryStatuses[0];
    }

    partial void OnLibraryStatusChanged(LibraryStatusTab? oldValue, LibraryStatusTab? newValue)
    {
        if (oldValue is not null && newValue is not null)
        {
            ScheduleReload();
        }
    }

    private void UpdateHeaderCount()
        => HeaderCountText = _loc.Format("Library.ItemsShownFormat", _pageSource.Count, Subtitle);

    public override async Task LoadAsync()
    {
        OnlineSearchEnabled = await _settings.GetBoolAsync(SettingKeys.OnlineSearchEnabled, SettingKeys.DefaultOnlineSearchEnabled);

        if (IsSearchPage || _preset.TagId is not null)
        {
            await Filters.LoadOptionsAsync(_preset.MediaType);
        }

        if (_preset.TagId is { } tagId)
        {
            Filters.BeginUpdate();
            foreach (var option in Filters.Tags)
            {
                option.IsSelected = option.Id == tagId;
            }

            // Same reasoning as Configure(): ReloadAsync() a few lines below already reloads
            // explicitly with this tag pre-selected, so firing Changed here would only schedule a
            // second, redundant reload.
            Filters.EndUpdateSilently();
        }

        // resetPage: false — LoadAsync runs both for a brand-new page (CurrentPage is already 1,
        // its field default) and for GoBack() resuming an existing LibraryViewModel instance,
        // where the user expects to land back on whatever page they were browsing, not page 1.
        await ReloadPageAsync(debounce: false, resetPage: false);
    }

    [RelayCommand]
    private async Task AddMedia()
    {
        if (_preset.MediaType is { } type && await _editorService.AddNewAsync(type))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private void OpenMedia(MediaCardViewModel? card)
    {
        if (card is not null)
        {
            _navigation.NavigateToDetail<MediaDetailViewModel>(vm => vm.MediaId = card.Id);
        }
    }

    [RelayCommand]
    private void BrowseSeasons() => _navigation.NavigateToDetail<SeasonsViewModel>();

    [RelayCommand]
    private void OpenRatingGuide() => _ratingGuide.Show();

    [RelayCommand(CanExecute = nameof(CanPrevPage))]
    private void PrevPage()
    {
        CurrentPage--;
        ApplyPage();
    }

    [RelayCommand(CanExecute = nameof(CanNextPage))]
    private void NextPage()
    {
        CurrentPage++;
        ApplyPage();
    }

    private bool CanPrevPage() => CurrentPage > 1;

    private bool CanNextPage() => CurrentPage < TotalPages;

    /// <summary>
    /// Called by the view whenever the number of cards that fit on one row changes (window
    /// resized, maximized, restored). The page size follows, so a page always ends on a full row.
    /// </summary>
    public void SetColumns(int columns)
    {
        if (columns < 1 || columns == _layout.Columns)
        {
            return;
        }

        _layout.Columns = columns;
        if (_hasLoaded)
        {
            ApplyPage();
        }
    }

    /// <summary>Jumps straight to the page typed into <see cref="PageJumpText"/>; ignores garbage/out-of-range input.</summary>
    [RelayCommand]
    private void GoToPage()
    {
        if (int.TryParse(PageJumpText, out var page) && page >= 1 && page <= TotalPages)
        {
            CurrentPage = page;
            ApplyPage();
        }

        PageJumpText = string.Empty;
    }

    [RelayCommand]
    private async Task SearchOnline()
    {
        if (!OnlineSearchEnabled)
        {
            if (!_dialogService.Confirm(_loc.Text("Online.EnablePrompt"), _loc.Text("Online.EnableTitle")))
            {
                return;
            }

            await _settings.SetAsync(SettingKeys.OnlineSearchEnabled, true.ToString());
            OnlineSearchEnabled = true;
        }

        var newId = await _onlineSearch.SearchAndImportAsync(EffectiveMediaType);
        if (newId is { } id)
        {
            await LoadAsync();
            _navigation.NavigateToDetail<MediaDetailViewModel>(vm => vm.MediaId = id);
        }
    }

    [RelayCommand]
    private async Task EditMedia(MediaCardViewModel? card)
    {
        if (card is not null && await _editorService.EditAsync(card.Id))
        {
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task DeleteMedia(MediaCardViewModel? card)
    {
        if (card is null)
        {
            return;
        }

        if (!_dialogService.Confirm(_loc.Format("Dialog.DeleteMediaFormat", card.Title), _loc.Text("Dialog.DeleteMediaTitle")))
        {
            return;
        }

        try
        {
            await _mediaService.DeleteAsync(card.Id);
            await _artwork.DeleteAllArtworkAsync(card.Id, card.MediaType);
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to delete media {MediaId}.", card.Id);
            _dialogService.ShowError(_loc.Text("Dialog.DeleteFailed"));
        }
    }

    private void ScheduleReload()
    {
        OnPropertyChanged(nameof(EmptyStateText));
        _ = ReloadPageAsync(debounce: true, resetPage: true);
    }

    private async Task ReloadPageAsync(bool debounce, bool resetPage)
    {
        _reloadCts?.Cancel();
        var cts = new CancellationTokenSource();
        _reloadCts = cts;

        try
        {
            if (debounce)
            {
                await Task.Delay(200, cts.Token);
            }
            await ReloadAsync(cts.Token, resetPage);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(_reloadCts, cts))
            {
                _reloadCts = null;
                IsBusy = false;
            }
            cts.Dispose();
        }
    }

    /// <param name="resetPage">
    /// Whether a changed result set should snap back to page 1 (the right call whenever a
    /// filter/sort/search change makes the old page number meaningless) or leave
    /// <see cref="CurrentPage"/> as-is (so <see cref="LoadAsync"/> can resume wherever a
    /// <c>GoBack()</c>-reused instance was left, per <see cref="ApplyPage"/>'s own clamping to
    /// whatever <see cref="TotalPages"/> the fresh result set actually has).
    /// </param>
    private async Task ReloadAsync(CancellationToken cancellationToken, bool resetPage)
    {
        IsBusy = true;
        try
        {
            var results = await _queryService.QueryAsync(
                Filters.BuildFilter(EffectiveMediaType) with
                {
                    Status = IsLibraryPage ? LibraryStatus?.Status : Filters.Status,
                    RatingOutdated = RatingOutdatedOnly ? true : null,
                },
                LibraryStatus?.RatingOutdated == true ? new MediaSortOption(MediaSortField.MyRating, true) : Filters.BuildSort(),
                cancellationToken);

            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            _pageSource = results.ToList();
            _hasLoaded = true;
            if (resetPage)
            {
                CurrentPage = 1;
            }

            ApplyPage();
            OnPropertyChanged(nameof(EmptyStateText));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to load the library view '{Title}'.", Title);
                _dialogService.ShowError(_loc.Text("Dialog.LoadLibraryFailed"));
            }
        }
    }

    private void ApplyPage()
    {
        var pageSize = _layout.PageSize;
        if (pageSize != _pageSize)
        {
            // The row width changed since CurrentPage was last counted (possibly while this page
            // sat on the back stack): stay on the page holding what was the first card on screen.
            CurrentPage = ((CurrentPage - 1) * _pageSize / pageSize) + 1;
            _pageSize = pageSize;
        }

        TotalPages = Math.Max(1, (int)Math.Ceiling(_pageSource.Count / (double)pageSize));
        CurrentPage = Math.Clamp(CurrentPage, 1, TotalPages);
        PagingVisible = TotalPages > 1;
        PageLabel = _loc.Format("Library.PageFormat", CurrentPage, TotalPages);

        Items.Clear();
        foreach (var media in _pageSource.Skip((CurrentPage - 1) * pageSize).Take(pageSize))
        {
            Items.Add(_cards.Create(media));
        }

        IsEmpty = _pageSource.Count == 0;
        UpdateHeaderCount();
        PrevPageCommand.NotifyCanExecuteChanged();
        NextPageCommand.NotifyCanExecuteChanged();
    }
}
