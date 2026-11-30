using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AniVault.Metadata;
using AniVault.Models;
using AniVault.Services;
using AniVault.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AniVault.ViewModels;

/// <summary>A provider option in the online-search picker.</summary>
public sealed record ProviderChoice(ExternalSource Source, string DisplayName, bool IsReady, string Description)
{
    // The themed ComboBox's closed-state content presenter falls back to ToString() when the
    // framework hands it the raw item instead of a DisplayMemberPath-derived template (seen with
    // this exact ComboBox template — see FilterChoice<T> for the same fix). Without this a record's
    // auto-generated ToString() ("ProviderChoice { Source = ... }") leaks straight into the UI.
    public override string ToString() => DisplayName;
}

/// <summary>
/// One online search result row. <see cref="IsSelected"/> is the app's own multi-select flag
/// (bound to <c>ListBoxItem.IsSelected</c> via the results list's <c>ItemContainerStyle</c>, so
/// Ctrl/Shift-click "just works" in <c>SelectionMode="Extended"</c>) — independent of which
/// single item is the current preview (<c>ListBox.SelectedItem</c>/<c>SelectedResult</c>).
/// </summary>
public sealed partial class OnlineResultViewModel : ObservableObject
{
    private readonly Action _onSelectionChanged;

    [ObservableProperty] private bool _isSelected;

    public OnlineResultViewModel(MetadataSearchResult result, bool showPoster, Action onSelectionChanged)
    {
        Result = result;
        TypeLabel = EnumDisplay.Label(result.MediaType);
        PosterUrl = showPoster ? result.PosterUrl : null;
        _onSelectionChanged = onSelectionChanged;
    }

    public MetadataSearchResult Result { get; }

    public string Title => Result.Title;

    public string? SecondaryTitle => Result.SecondaryTitle;

    public string? YearLabel => Result.Year?.ToString();

    public string TypeLabel { get; }

    public string? PosterUrl { get; }

    public string? Summary => Result.Summary;

    partial void OnIsSelectedChanged(bool value) => _onSelectionChanged();
}

/// <summary>
/// Backs the modal "Search online" window: pick a provider, search, preview a result, then
/// explicitly add it to the local library. Every network call here is triggered by a button.
/// </summary>
public sealed partial class OnlineSearchViewModel : ObservableObject
{
    private readonly IMetadataService _metadata;
    private readonly IMetadataImporter _importer;
    private readonly ISettingsService _settings;
    private readonly IDialogService _dialog;
    private readonly ILogger<OnlineSearchViewModel> _logger;
    private readonly ILocalizationService _loc;

    private CancellationTokenSource? _cts;

    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private ProviderChoice? _selectedProvider;
    [ObservableProperty] private MediaType? _preferredMediaType;
    [ObservableProperty] private OnlineResultViewModel? _selectedResult;
    [ObservableProperty] private MediaMetadata? _preview;
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private bool _isLoadingPreview;
    [ObservableProperty] private bool _isImporting;
    [ObservableProperty] private string? _statusMessage;
    [ObservableProperty] private bool _posterDownloadAllowed;
    [ObservableProperty] private bool _downloadPoster;
    [ObservableProperty] private bool _downloadBackdrop;
    [ObservableProperty] private bool _importGenresAsTags = true;

    public OnlineSearchViewModel(
        IMetadataService metadata,
        IMetadataImporter importer,
        ISettingsService settings,
        IDialogService dialog,
        ILocalizationService loc,
        ILogger<OnlineSearchViewModel> logger)
    {
        _metadata = metadata;
        _importer = importer;
        _settings = settings;
        _dialog = dialog;
        _loc = loc;
        _logger = logger;
    }

    public event Action? RequestClose;

    public int? ImportedMediaId { get; private set; }

    public ObservableCollection<ProviderChoice> Providers { get; } = new();

    public ObservableCollection<OnlineResultViewModel> Results { get; } = new();

    public string HeaderText => PreferredMediaType is { } t
        ? _loc.Format("Online.TitleFormat", EnumDisplay.Label(t))
        : _loc.Text("Online.Title");

    public bool HasPreview => Preview is not null;

    // ---- Preview formatting ------------------------------------------------

    public string? PreviewTitle => Preview?.Title;
    public string? PreviewOriginalTitle => Preview?.OriginalTitle;
    public string? PreviewDescription => Preview?.Description;
    public string? PreviewPosterUrl => PosterDownloadAllowed ? Preview?.PosterUrl : null;

    public string? PreviewFacts
    {
        get
        {
            if (Preview is not { } p)
            {
                return null;
            }

            var parts = new List<string> { EnumDisplay.Label(p.MediaType) };
            if (p.AirYear is { } year)
            {
                parts.Add(p.AirSeason is { } s ? $"{year} · {EnumDisplay.Label(s)}" : year.ToString());
            }

            if (p.EpisodeCount is { } eps and > 0)
            {
                parts.Add(_loc.Format("Online.EpisodesFormat", eps));
            }

            if (p.RuntimeMinutes is { } rt and > 0)
            {
                parts.Add(_loc.Format("Detail.RuntimeMinFormat", rt));
            }

            if (p.ProviderRating is { } rating and > 0)
            {
                parts.Add(_loc.Format("Online.ProviderScoreFormat", rating.ToString("0.0")));
            }

            return string.Join("  ·  ", parts);
        }
    }

    public string? PreviewGenres => Preview is { Genres.Count: > 0 } p ? string.Join(", ", p.Genres) : null;

    public string? PreviewGenresLine => PreviewGenres is { } g ? _loc.Format("Online.GenresFormat", g) : null;

    /// <summary>How many result rows the user has Ctrl/Shift-selected (independent of <see cref="SelectedResult"/>).</summary>
    public int SelectedCount => Results.Count(r => r.IsSelected);

    public string AddButtonLabel => SelectedCount > 1
        ? _loc.Format("Online.AddManyFormat", SelectedCount)
        : _loc.Text("Online.AddToLibrary");

    public async Task InitializeAsync(MediaType? preferredMediaType)
    {
        PreferredMediaType = preferredMediaType;
        OnPropertyChanged(nameof(HeaderText));

        PosterDownloadAllowed = await _settings.GetBoolAsync(SettingKeys.PosterDownloadEnabled, SettingKeys.DefaultPosterDownloadEnabled);
        DownloadPoster = PosterDownloadAllowed;
        DownloadBackdrop = PosterDownloadAllowed;

        Providers.Clear();
        var infos = await _metadata.GetProvidersAsync();
        foreach (var info in infos)
        {
            Providers.Add(new ProviderChoice(info.Source, info.DisplayName, info.IsReady, info.Description));
        }

        var active = await _metadata.GetActiveProviderAsync();
        SelectedProvider =
            Providers.FirstOrDefault(p => p.Source == active && p.IsReady)
            ?? Providers.FirstOrDefault(p => p.IsReady)
            ?? Providers.FirstOrDefault();
    }

    partial void OnSelectedResultChanged(OnlineResultViewModel? value)
    {
        _ = LoadPreviewAsync(value);
    }

    partial void OnPreviewChanged(MediaMetadata? value)
    {
        OnPropertyChanged(nameof(HasPreview));
        OnPropertyChanged(nameof(PreviewTitle));
        OnPropertyChanged(nameof(PreviewOriginalTitle));
        OnPropertyChanged(nameof(PreviewDescription));
        OnPropertyChanged(nameof(PreviewPosterUrl));
        OnPropertyChanged(nameof(PreviewFacts));
        OnPropertyChanged(nameof(PreviewGenres));
        OnPropertyChanged(nameof(PreviewGenresLine));
        AddToLibraryCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private async Task Search()
    {
        if (SelectedProvider is not { } provider)
        {
            return;
        }

        if (!provider.IsReady)
        {
            StatusMessage = _loc.Format("Online.ProviderNeedsKeyFormat", provider.DisplayName);
            return;
        }

        if (string.IsNullOrWhiteSpace(Query))
        {
            return;
        }

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        IsSearching = true;
        StatusMessage = null;
        Results.Clear();
        Preview = null;

        try
        {
            var found = await _metadata.SearchAsync(provider.Source, Query, PreferredMediaType, _cts.Token);
            foreach (var result in found)
            {
                Results.Add(new OnlineResultViewModel(result, PosterDownloadAllowed, RaiseSelectionChanged));
            }

            StatusMessage = Results.Count == 0 ? _loc.Text("Online.NoResults") : null;
            RaiseSelectionChanged();
        }
        catch (OperationCanceledException)
        {
        }
        catch (MetadataProviderException ex)
        {
            StatusMessage = ex.Message;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Online search failed.");
            StatusMessage = _loc.Text("Online.SearchFailed");
        }
        finally
        {
            IsSearching = false;
        }
    }

    private async Task LoadPreviewAsync(OnlineResultViewModel? result)
    {
        Preview = null;
        if (result is null || SelectedProvider is not { } provider)
        {
            return;
        }

        IsLoadingPreview = true;
        StatusMessage = null;
        try
        {
            Preview = await _metadata.GetDetailsAsync(provider.Source, result.Result.ExternalId, CancellationToken.None);
            if (Preview is null)
            {
                StatusMessage = _loc.Text("Online.NoDetails");
            }
        }
        catch (MetadataProviderException ex)
        {
            StatusMessage = ex.Message;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load online preview.");
            StatusMessage = _loc.Text("Online.DetailsFailed");
        }
        finally
        {
            IsLoadingPreview = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task AddToLibrary()
    {
        if (SelectedCount > 1)
        {
            await AddManyToLibraryAsync();
            return;
        }

        if (Preview is not { } metadata)
        {
            return;
        }

        IsImporting = true;
        try
        {
            var duplicate = await _importer.CheckDuplicateAsync(metadata);
            if (duplicate is { IsPossibleDuplicate: true, ExistingMediaId: { } existingId })
            {
                var choice = _dialog.AskThreeWay(
                    duplicate.Reason ?? _loc.Text("Online.DupFallback"),
                    _loc.Text("Online.DuplicateTitle"), _loc.Text("Online.DupOpenExisting"), _loc.Text("Online.DupAddAnyway"));

                if (choice == DialogChoice.Cancel)
                {
                    return;
                }

                if (choice == DialogChoice.Primary)
                {
                    ImportedMediaId = existingId;
                    RequestClose?.Invoke();
                    return;
                }
            }

            var options = new MetadataImportOptions(
                ImportGenresAsTags,
                DownloadPoster && PosterDownloadAllowed,
                DownloadBackdrop && PosterDownloadAllowed);

            ImportedMediaId = await _importer.ImportAsync(metadata, options);
            RequestClose?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Import from online result failed.");
            _dialog.ShowError(_loc.Text("Online.ImportFailed"));
        }
        finally
        {
            IsImporting = false;
        }
    }

    /// <summary>
    /// Ctrl/Shift-selected multiple rows: fetch full details and import each one with the same
    /// checkbox options, one request at a time (every call here is still only happening because
    /// the user pressed this one button). A possible duplicate is skipped rather than prompted —
    /// asking once per row would defeat the point of a batch add — and reported in the summary.
    /// </summary>
    private async Task AddManyToLibraryAsync()
    {
        if (SelectedProvider is not { } provider)
        {
            return;
        }

        var targets = Results.Where(r => r.IsSelected).ToList();
        var options = new MetadataImportOptions(
            ImportGenresAsTags,
            DownloadPoster && PosterDownloadAllowed,
            DownloadBackdrop && PosterDownloadAllowed);

        IsImporting = true;
        var imported = 0;
        var skipped = 0;
        var failed = 0;
        int? lastImportedId = null;

        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                var target = targets[i];
                StatusMessage = _loc.Format("Online.BatchImportProgressFormat", i + 1, targets.Count, target.Title);

                try
                {
                    var metadata = await _metadata.GetDetailsAsync(provider.Source, target.Result.ExternalId, CancellationToken.None);
                    if (metadata is null)
                    {
                        failed++;
                        continue;
                    }

                    var duplicate = await _importer.CheckDuplicateAsync(metadata);
                    if (duplicate.IsPossibleDuplicate)
                    {
                        skipped++;
                        continue;
                    }

                    lastImportedId = await _importer.ImportAsync(metadata, options);
                    imported++;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Batch import failed for {ExternalId}.", target.Result.ExternalId);
                    failed++;
                }
            }

            ImportedMediaId = lastImportedId;
            StatusMessage = null;
            _dialog.ShowInfo(_loc.Format("Online.BatchImportSummaryFormat", imported, skipped, failed));

            if (imported > 0)
            {
                RequestClose?.Invoke();
            }
        }
        finally
        {
            IsImporting = false;
        }
    }

    private bool CanImport() => !IsImporting && (SelectedCount > 1 || Preview is not null);

    private void RaiseSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(AddButtonLabel));
        AddToLibraryCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        RequestClose?.Invoke();
    }
}
