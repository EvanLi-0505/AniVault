using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using AniVault.Models;
using AniVault.Services;
using AniVault.Services.Artwork;
using AniVault.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AniVault.ViewModels;

/// <summary>A tag reference shown on the detail page.</summary>
public sealed record TagLink(int Id, string Name);

/// <summary>
/// The media detail page: full metadata, quick personal-data toggles, and an episode
/// checklist. Every action works offline and writes straight to the local database.
/// </summary>
public sealed partial class MediaDetailViewModel : ViewModelBase
{
    private readonly IMediaService _mediaService;
    private readonly IMediaEditorService _editorService;
    private readonly IDialogService _dialogService;
    private readonly INavigationService _navigation;
    private readonly IArtworkService _artwork;
    private readonly Metadata.IMetadataService _metadata;
    private readonly Metadata.IMetadataImporter _metadataImporter;
    private readonly ISettingsService _settings;
    private readonly IRatingCalculatorService _ratingCalculator;
    private readonly IMediaReviewLauncher _reviewLauncher;
    private readonly ILocalizationService _loc;
    private readonly ILogger<MediaDetailViewModel> _logger;

    private Media? _media;
    private bool _applyingModel;

    [ObservableProperty] private int _mediaId;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string? _originalTitle;
    [ObservableProperty] private string? _description;
    [ObservableProperty] private string? _notes;
    [ObservableProperty] private string _typeLabel = string.Empty;
    [ObservableProperty] private string? _broadcastLabel;
    [ObservableProperty] private string? _dateRangeLabel;
    [ObservableProperty] private string? _runtimeLabel;
    [ObservableProperty] private string? _countryLabel;
    [ObservableProperty] private string? _website;
    [ObservableProperty] private bool _hasTags;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRating))]
    private double? _myRating;

    [ObservableProperty] private bool _ratingOutdated;
    [ObservableProperty] private WatchStatus _status;
    [ObservableProperty] private bool _isFavorite;
    [ObservableProperty] private bool _isLiked;
    [ObservableProperty] private bool _showOnHome;
    [ObservableProperty] private ImageSource? _poster;
    [ObservableProperty] private ImageSource? _backdrop;
    [ObservableProperty] private bool _hasBackdrop;
    [ObservableProperty] private string _episodeProgressLabel = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEpisodeList))]
    private bool _hasEpisodes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEpisodeList))]
    private bool _episodeListHidden;
    [ObservableProperty] private bool _canGenerateEpisodes;
    [ObservableProperty] private bool _showCompleteSuggestion;
    [ObservableProperty] private bool _canRefreshMetadata;
    [ObservableProperty] private bool _isRefreshingMetadata;

    public MediaDetailViewModel(
        IMediaService mediaService,
        IMediaEditorService editorService,
        IDialogService dialogService,
        INavigationService navigation,
        IArtworkService artwork,
        Metadata.IMetadataService metadata,
        Metadata.IMetadataImporter metadataImporter,
        ISettingsService settings,
        IRatingCalculatorService ratingCalculator,
        IMediaReviewLauncher reviewLauncher,
        ILocalizationService loc,
        ILogger<MediaDetailViewModel> logger,
        PlaybackViewModel playback)
    {
        _mediaService = mediaService;
        _editorService = editorService;
        _dialogService = dialogService;
        _navigation = navigation;
        _loc = loc;
        _artwork = artwork;
        _metadata = metadata;
        _metadataImporter = metadataImporter;
        _settings = settings;
        _ratingCalculator = ratingCalculator;
        _reviewLauncher = reviewLauncher;
        _logger = logger;
        Playback = playback;
    }

    public PlaybackViewModel Playback { get; }
    internal bool AllowPresetLookup { get; set; } = true;

    public ObservableCollection<EpisodeRowViewModel> Episodes { get; } = new();

    /// <summary>The checklist itself; the section header and progress count stay visible either way.</summary>
    public bool ShowEpisodeList => HasEpisodes && !EpisodeListHidden;

    /// <summary>Tag chips; clicking one opens a filtered view.</summary>
    public ObservableCollection<TagLink> Tags { get; } = new();

    public WatchStatus[] StatusOptions { get; } = WatchStatusOrder.All;

    public bool HasWebsite => !string.IsNullOrWhiteSpace(Website);

    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    public override async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            _media = await _mediaService.GetByIdAsync(MediaId);
            if (_media is null)
            {
                _dialogService.ShowError(_loc.Text("Detail.NotFound"));
                _navigation.GoBack();
                return;
            }

            ApplyModel(_media);
            var aliases = $"{_media.OriginalTitle}\n{_media.AlternativeTitles}"
                .Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            await Playback.LoadAsync(Title, _media.EpisodeCount, _media.Episodes, aliases, _media.Id);
            if (AllowPresetLookup && ReferenceEquals(_navigation.CurrentViewModel, this))
            {
                _ = Playback.LoadPresetEpisodesCommand.ExecuteAsync(null);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load media detail {MediaId}.", MediaId);
            _dialogService.ShowError(_loc.Text("Detail.OpenFailed"));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ApplyModel(Media media)
    {
        _applyingModel = true;

        Title = media.Title;
        OriginalTitle = string.Equals(media.OriginalTitle, media.Title, StringComparison.Ordinal) ? null : media.OriginalTitle;
        Description = media.Description;
        Notes = media.Notes;
        TypeLabel = _loc.Format("Detail.TypeFormat", EnumDisplay.Label(media.MediaType));

        var broadcast = FormatBroadcast(media);
        BroadcastLabel = broadcast is null ? null : _loc.Format("Detail.BroadcastFormat", broadcast);

        var range = FormatDateRange(media);
        DateRangeLabel = range is null ? null : _loc.Format("Detail.DatesFormat", range);

        RuntimeLabel = media.RuntimeMinutes is { } r and > 0
            ? _loc.Format("Detail.RuntimeFormat", _loc.Format("Detail.RuntimeMinFormat", r))
            : null;
        CountryLabel = media.Country is { } c ? _loc.Format("Detail.CountryFormat", c) : null;
        Website = media.OfficialWebsite;
        Tags.Clear();
        foreach (var mt in media.MediaTags.Where(mt => mt.Tag is not null).OrderBy(mt => mt.Tag!.Name))
        {
            Tags.Add(new TagLink(mt.TagId, mt.Tag!.Name));
        }

        HasTags = Tags.Count > 0;
        MyRating = media.MyRating;
        RatingOutdated = media.RatingOutdated;
        Status = media.Status;
        IsFavorite = media.IsFavorite;
        IsLiked = media.IsLiked;
        ShowOnHome = media.ShowOnHome;

        OnPropertyChanged(nameof(HasWebsite));
        OnPropertyChanged(nameof(HasDescription));
        OnPropertyChanged(nameof(HasNotes));

        Episodes.Clear();
        foreach (var episode in media.Episodes.OrderBy(e => e.EpisodeNumber))
        {
            Episodes.Add(new EpisodeRowViewModel(episode, PersistEpisodeWatchedAsync));
        }

        HasEpisodes = media.Episodes.Count > 0;
        EpisodeListHidden = media.EpisodeListHidden;
        CanGenerateEpisodes = !HasEpisodes && media.EpisodeCount is > 0;
        UpdateEpisodeProgress(media);

        _ = RefreshCanRefreshAsync(media);
        _ = LoadArtworkAsync(media);

        _applyingModel = false;
    }

    private async Task LoadArtworkAsync(Media media)
    {
        Poster = await ImageLoading.LoadAsync(_artwork.GetPosterPath(media), decodePixelWidth: 500);

        var backdrop = await ImageLoading.LoadAsync(_artwork.GetBackdropPath(media), decodePixelWidth: 1280);
        Backdrop = backdrop;
        HasBackdrop = backdrop is not null;
    }

    partial void OnStatusChanged(WatchStatus value)
    {
        if (_applyingModel || _media is null)
        {
            return;
        }

        _ = RunAsync(async () =>
        {
            await _mediaService.SetStatusAsync(_media.Id, value);
            await ReloadAsync();
        });
    }

    partial void OnMyRatingChanged(double? value)
    {
        if (_applyingModel || _media is null)
        {
            return;
        }

        // Rating again is what the "rating to update" flag is waiting for.
        RatingOutdated = false;
        _media.RatingOutdated = false;
        _ = RunAsync(() => _mediaService.SetRatingAsync(_media.Id, value));
    }

    public bool HasRating => MyRating is > 0;

    [RelayCommand]
    private Task ToggleRatingOutdated()
    {
        if (_media is null)
        {
            return Task.CompletedTask;
        }

        RatingOutdated = !RatingOutdated;
        _media.RatingOutdated = RatingOutdated;
        return RunAsync(() => _mediaService.SetRatingOutdatedAsync(_media.Id, RatingOutdated));
    }

    [RelayCommand]
    private Task OpenReview() => _reviewLauncher.OpenAsync(MediaId);

    [RelayCommand]
    private async Task OpenRatingCalculator()
    {
        if (_media is not { } media)
        {
            return;
        }

        var score = await _ratingCalculator.RunAsync(media.Title);
        if (score is not { } value)
        {
            return;
        }

        await RunAsync(async () =>
        {
            // The shell can navigate while the questionnaire is open. Save to its original title,
            // including when the score is the same and only the "rating to update" flag changes.
            await _mediaService.SetRatingAsync(media.Id, value);
            if (_navigation.CurrentViewModel is MediaDetailViewModel detail && detail.MediaId == media.Id)
            {
                await detail.ReloadAsync();
            }
        });
    }

    [RelayCommand]
    private void GoBack() => _navigation.GoBack();

    [RelayCommand]
    private Task ToggleEpisodeList()
    {
        if (_media is null)
        {
            return Task.CompletedTask;
        }

        EpisodeListHidden = !EpisodeListHidden;
        _media.EpisodeListHidden = EpisodeListHidden;
        return RunAsync(() => _mediaService.SetEpisodeListHiddenAsync(_media.Id, EpisodeListHidden));
    }

    private async Task RefreshCanRefreshAsync(Media media)
    {
        var hasExternalId = media.ExternalIds.Count > 0;
        var onlineEnabled = await _settings.GetBoolAsync(SettingKeys.OnlineSearchEnabled, SettingKeys.DefaultOnlineSearchEnabled);
        CanRefreshMetadata = hasExternalId && onlineEnabled;
    }

    [RelayCommand]
    private async Task RefreshMetadata(CancellationToken ct)
    {
        if (_media is null || _media.ExternalIds.Count == 0)
        {
            return;
        }

        if (!_dialogService.Confirm(_loc.Text("Detail.RefreshConfirm"), _loc.Text("Detail.RefreshConfirmTitle")))
        {
            return;
        }

        var mediaId = _media.Id;
        var externalId = _media.ExternalIds[0];
        IsRefreshingMetadata = true;
        try
        {
            var metadata = await _metadata.RefreshDetailsAsync(externalId.Source, externalId.ExternalId, ct);
            ct.ThrowIfCancellationRequested();
            if (metadata is null)
            {
                _dialogService.ShowWarning(_loc.Text("Detail.RefreshNoData"));
                return;
            }

            await _metadataImporter.RefreshAsync(mediaId, metadata, ct);
            ct.ThrowIfCancellationRequested();
            await ReloadAsync();
            _dialogService.ShowInfo(_loc.Text("Detail.RefreshDone"));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Metadata.MetadataProviderException ex) when (!ct.IsCancellationRequested)
        {
            _dialogService.ShowWarning(ex.Message);
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                _logger.LogError("Metadata refresh failed for media {MediaId} with {Failure}.", mediaId, ex.GetType().Name);
                _dialogService.ShowError(_loc.Text("Detail.RefreshFailed"));
            }
        }
        finally
        {
            IsRefreshingMetadata = false;
        }
    }

    [RelayCommand]
    private void OpenTag(TagLink? tag)
    {
        if (tag is not null)
        {
            _navigation.NavigateToDetail<LibraryViewModel>(vm => vm.Configure(new LibraryPreset(
                _loc.Format("Library.Preset.TagFormat", tag.Name), _loc.Text("Library.Preset.TagSub"), TagId: tag.Id)));
        }
    }

    [RelayCommand]
    private async Task ToggleFavorite()
    {
        if (_media is null)
        {
            return;
        }

        IsFavorite = !IsFavorite;
        await _mediaService.SetFavoriteAsync(_media.Id, IsFavorite);
    }

    [RelayCommand]
    private async Task ToggleLiked()
    {
        if (_media is null)
        {
            return;
        }

        IsLiked = !IsLiked;
        await _mediaService.SetLikedAsync(_media.Id, IsLiked);
    }

    [RelayCommand]
    private async Task ToggleShowOnHome()
    {
        if (_media is null)
        {
            return;
        }

        ShowOnHome = !ShowOnHome;
        await _mediaService.SetShowOnHomeAsync(_media.Id, ShowOnHome);
    }

    [RelayCommand]
    private async Task Edit()
    {
        if (_media is not null && await _editorService.EditAsync(_media.Id))
        {
            await ReloadAsync();
        }
    }

    [RelayCommand]
    private async Task Delete()
    {
        if (_media is null)
        {
            return;
        }

        if (!_dialogService.Confirm(_loc.Format("Dialog.DeleteMediaFormat", _media.Title), _loc.Text("Dialog.DeleteMediaTitle")))
        {
            return;
        }

        await _mediaService.DeleteAsync(_media.Id);
        await _artwork.DeleteAllArtworkAsync(_media.Id, _media.MediaType);
        _navigation.GoBack();
    }

    [RelayCommand]
    private async Task GenerateEpisodes()
    {
        if (_media?.EpisodeCount is not { } count || count <= 0)
        {
            return;
        }

        await _mediaService.SyncEpisodeListAsync(_media.Id, count);
        await ReloadAsync();
    }

    [RelayCommand]
    private async Task MarkCompleted()
    {
        if (_media is null)
        {
            return;
        }

        await _mediaService.SetStatusAsync(_media.Id, WatchStatus.Completed);
        await ReloadAsync();
    }

    [RelayCommand]
    private void OpenWebsite()
    {
        if (string.IsNullOrWhiteSpace(Website))
        {
            return;
        }

        if (!Uri.TryCreate(Website, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            _dialogService.ShowWarning(_loc.Text("Detail.BadWebsite"));
            return;
        }

        // Opens in the user's normal browser — AniVault never embeds web content.
        Process.Start(new ProcessStartInfo { FileName = uri.ToString(), UseShellExecute = true });
    }

    private async Task ReloadAsync()
    {
        _media = await _mediaService.GetByIdAsync(MediaId);
        if (_media is not null)
        {
            ApplyModel(_media);
        }
    }

    private readonly SemaphoreSlim _episodeWrites = new(1);

    private void UpdateEpisodeProgress(Media media)
    {
        var watched = media.Episodes.Count(episode => episode.IsWatched);
        var total = media.EpisodeCount ?? media.Episodes.Count;
        EpisodeProgressLabel = total > 0
            ? _loc.Format("Detail.EpisodeProgressFormat", watched, total)
            : _loc.Text("Detail.NoEpisodeList");
        ShowCompleteSuggestion = HasEpisodes && watched == media.Episodes.Count
            && media.Status is not (WatchStatus.Completed or WatchStatus.Rewatching);
    }

    private async Task PersistEpisodeWatchedAsync(int episodeId, bool isWatched)
    {
        await _episodeWrites.WaitAsync();
        try
        {
            await _mediaService.SetEpisodeWatchedAsync(episodeId, isWatched);
            if (_media is { } media && media.Episodes.FirstOrDefault(episode => episode.Id == episodeId) is { } updated)
            {
                updated.IsWatched = isWatched;
                updated.WatchedAt = isWatched ? DateTime.UtcNow : null;
                UpdateEpisodeProgress(media);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to update episode {EpisodeId}.", episodeId);
            if (_media?.Episodes.FirstOrDefault(episode => episode.Id == episodeId) is { } rollback
                && Episodes.FirstOrDefault(row => row.Id == episodeId) is { } row && row.IsWatched == isWatched)
            {
                row.RestoreWatched(rollback.IsWatched);
            }
            _dialogService.ShowError(_loc.Text("Detail.SaveActionFailed"));
        }
        finally
        {
            _episodeWrites.Release();
        }
    }

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Detail page action failed for media {MediaId}.", MediaId);
            _dialogService.ShowError(_loc.Text("Detail.SaveActionFailed"));
        }
    }

    private static string? FormatBroadcast(Media media)
    {
        if (media.MediaType == MediaType.Anime)
        {
            if (media.AirYear is { } year)
            {
                return media.AirSeason is { } season ? $"{year} · {EnumDisplay.Label(season)}" : year.ToString();
            }

            return media.AirSeason is { } onlySeason ? EnumDisplay.Label(onlySeason) : null;
        }

        return media.AirYear?.ToString();
    }

    private static string? FormatDateRange(Media media)
    {
        static string? Fmt(DateOnly? d) => d?.ToString("yyyy-MM-dd");
        var start = Fmt(media.StartDate);
        var end = Fmt(media.EndDate);
        return (start, end) switch
        {
            (null, null) => null,
            (not null, null) => start,
            (null, not null) => $"→ {end}",
            _ => $"{start} → {end}",
        };
    }
}
