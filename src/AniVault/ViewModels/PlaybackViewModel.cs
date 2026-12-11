using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using AniVault.Metadata;
using AniVault.Models;
using AniVault.Playback;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AniVault.ViewModels;

public sealed record PlaybackEpisodeChoice(int? Number, string Title, PlaybackEpisode? Episode = null, bool ShowNumber = true)
{
    public bool OpensBrowser => Episode is { CanPlayInApp: false };
    public int? DisplayNumber => ShowNumber ? Number : null;
    public override string ToString() => Title;
}

public sealed record PlaybackSourceChoice(PlaybackSource Source, SourceCardIcon Icon, string? Subtitle = null,
    bool IsCurrent = false)
{
    public string Name => Icon.Name;
}

public sealed partial class PlaybackViewModel(
    IPlaybackCatalog catalog, IPlaybackLauncher launcher, INativePlaybackLauncher native, ILocalizationService loc,
    IPlaybackCache cache, ISeasonDownloadLauncher downloadLauncher, ILogger<PlaybackViewModel>? logger = null,
    ISettingsService? settings = null, IAppPathService? paths = null) : ViewModelBase
{
    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _searchTitle = string.Empty;
    [ObservableProperty] private string? _message;
    [ObservableProperty] private string? _toastMessage;
    [ObservableProperty] private bool _isLoadingPresets;
    [ObservableProperty] private bool _hasYouTubeKey;
    [ObservableProperty] private IReadOnlyList<PlaybackSource> _sources = [];
    [ObservableProperty] private IReadOnlyList<PlaybackSource> _sourceOptions = [];
    [ObservableProperty] private IReadOnlyList<PlaybackSourceChoice> _sourceChoices = [];
    [ObservableProperty] private PlaybackSource? _sourcePreference;
    [ObservableProperty] private PlaybackSource? _selectedSource;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlaylists))]
    private IReadOnlyList<PlaybackPlaylist> _playlists = [];
    [ObservableProperty] private PlaybackPlaylist? _selectedPlaylist;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPlayListedEpisodes))]
    private IReadOnlyList<PlaybackEpisode> _episodes = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEpisodeChoices))]
    private IReadOnlyList<PlaybackEpisodeChoice> _episodeChoices = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ResolvedSourceName))]
    private bool _hasLookedUp;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlaylists))]
    private bool _needsTitleConfirmation;
    [ObservableProperty] private string _manualUrl = string.Empty;

    private IReadOnlyList<PlaybackResult> _results = [];
    private IReadOnlyList<PlaybackEpisodeChoice> _localChoices = [];
    private IReadOnlyList<string> _knownAliases = [];
    private string _libraryTitle = string.Empty;
    private PlaybackSource? _automatic;
    private int _toastSequence;
    private readonly Dictionary<PlaybackSource, (PlaybackPlaylist Playlist, IReadOnlyList<PlaybackEpisode> Episodes)> _loaded = new();

    public async Task LoadAsync(string title, int? episodeCount = null, IReadOnlyList<Episode>? localEpisodes = null,
        IReadOnlyList<string>? knownAliases = null, int mediaId = 0)
    {
        CancelLookup();
        OpenChoiceCommand.Cancel();
        OpenEpisodeWebsiteCommand.Cancel();
        CancelSeasonDownload();
        DismissToast();
        _results = [];
        _loaded.Clear();
        HasLookedUp = false;
        Enabled = await catalog.IsEnabledAsync();
        _knownAliases = knownAliases ?? [];
        _libraryTitle = title;
        SearchTitle = title;
        var known = (localEpisodes ?? []).Where(episode => episode.EpisodeNumber > 0)
            .GroupBy(episode => episode.EpisodeNumber).ToDictionary(group => group.Key, group => group.First().Title);
        var count = Math.Clamp(Math.Max(episodeCount ?? 0, known.Keys.DefaultIfEmpty().Max()), 0, 150);
        _localChoices = Enumerable.Range(1, count).Select(number =>
            known.GetValueOrDefault(number) is { Length: > 0 } label
                ? new PlaybackEpisodeChoice(number, label)
                : new PlaybackEpisodeChoice(number, loc.Format("Playback.EpisodeFormat", number), ShowNumber: false)).ToArray();
        var defaultId = await catalog.GetDefaultSourceIdAsync();
        var choices = (await catalog.GetSourceCardsAsync()).Where(card => card.Enabled)
            .Select(card =>
            {
                var source = card.Source.NameKey is { } key ? card.Source with { Name = loc.Text(key) } : card.Source;
                var subtitle = loc.Text(PlaybackSourceDescription.Capability(source));
                if (card.Id == defaultId)
                {
                    subtitle += "  ·  " + loc.Text("Playback.Card.Default");
                }
                return (card.Id, Choice: new PlaybackSourceChoice(source, SourceCardIcon.For(source.Name, card), subtitle));
            })
            .ToArray();
        Sources = choices.Select(item => item.Choice.Source).OrderByDescending(source => source.IsPreset).ToArray();
        HasYouTubeKey = await catalog.HasYouTubeKeyAsync();
        _automatic = new PlaybackSource(loc.Text("Playback.AutoSource"), null, null);
        SourceOptions = [_automatic, .. Sources];
        SourceChoices = [new(_automatic, new(_automatic.Name, null)), .. choices.Select(item => item.Choice)];
        SourcePreference = choices.FirstOrDefault(item => item.Id == defaultId).Choice?.Source ?? _automatic;
        SelectSource(SourcePreference == _automatic ? BestSource() : SourcePreference);
        RefreshChoices();
        _mediaId = mediaId;
        await RefreshOfflineAsync();
        DownloadDestination = _offlineFolder is null ? null : Path.GetDirectoryName(_offlineFolder);
        _downloadDefaultsLoaded = false;
        OnPropertyChanged(nameof(LibraryTitle));
    }

    partial void OnSelectedSourceChanged(PlaybackSource? value)
    {
        ClearDownloadSelection();
        var result = _results.FirstOrDefault(r => r.Source == value);
        Playlists = result?.Playlists ?? [];
        SelectedPlaylist = value is not null && _loaded.TryGetValue(value, out var loaded)
            ? loaded.Playlist : result?.LoadedPlaylist ?? Playlists.FirstOrDefault();
        UpdateEpisodes(result);
        OnPropertyChanged(nameof(HasChannelSearch));
        OnPropertyChanged(nameof(ResolvedSourceName));
        OnPropertyChanged(nameof(ShowSelectHint));
    }

    partial void OnSourcePreferenceChanged(PlaybackSource? value)
    {
        CancelLookup();
        OpenEpisodeWebsiteCommand.Cancel();
        if (value is not null)
        {
            SelectSource(value == _automatic ? BestSource() : value);
        }
        OnPropertyChanged(nameof(ResolvedSourceName));
    }

    public string? ResolvedSourceName => HasLookedUp && SourcePreference == _automatic && SelectedSource is { } source
        && _results.Any(result => result.Source == source && (result.Episodes.Count > 0 || result.Playlists.Count > 0))
        ? loc.Format("Playback.MatchedSource", source.Name) : null;

    private PlaybackSource? BestSource()
        => BestMatch(_results.Where(result => result.Source.IsPreset))
            ?? BestMatch(_results)
            ?? Sources.FirstOrDefault(source => source.IsPreset && !source.IsBrowserOnly)
            ?? Sources.FirstOrDefault();

    private static PlaybackSource? BestMatch(IEnumerable<PlaybackResult> results)
    {
        var matches = results as IReadOnlyList<PlaybackResult> ?? results.ToArray();
        return (matches.FirstOrDefault(r => !WebsiteEpisodes.Supports(r.Source.Provider) && r.Episodes.Any(e => e.CanPlayInApp))
            ?? matches.FirstOrDefault(r => r.Episodes.Any(e => e.CanPlayInApp))
            ?? matches.FirstOrDefault(r => r.Episodes.Count > 0)
            ?? matches.FirstOrDefault(r => r.Playlists.Count > 0))?.Source;
    }

    private void SelectSource(PlaybackSource? source)
    {
        if (SelectedSource == source)
        {
            OnSelectedSourceChanged(source);
        }
        else
        {
            SelectedSource = source;
        }
    }

    partial void OnSelectedPlaylistChanged(PlaybackPlaylist? value)
    {
        ClearDownloadSelection();
        UpdateEpisodes(_results.FirstOrDefault(r => r.Source == SelectedSource));
    }

    private string? EpisodeMessage(PlaybackSource? source)
        => source is not null && WebsiteEpisodes.Supports(source.Provider)
            ? loc.Text(WebsiteEpisodes.HasDirectLines(source.Provider) ? "Playback.DirectEpisodeHint" : "Playback.WebsiteEpisodeHint")
            : null;

    private void UpdateEpisodes(PlaybackResult? result)
    {
        NeedsTitleConfirmation = false;
        if (SelectedSource is { } source && _loaded.TryGetValue(source, out var loaded)
            && loaded.Playlist == SelectedPlaylist)
        {
            Episodes = loaded.Episodes;
            Message = Episodes.Count > 0 ? EpisodeMessage(source) : loc.Text("Playback.NoResults");
            return;
        }

        Episodes = result is not null && (result.Playlists.Count == 0 || result.LoadedPlaylist == SelectedPlaylist)
            ? result.Episodes : [];
        NeedsTitleConfirmation = Episodes.Count == 0 && result is { Playlists.Count: > 0 };
        Message = result switch
        {
            _ when Episodes.Count > 0 => EpisodeMessage(SelectedSource),
            { AccessFailure: { } failure } => ProviderFailureMessage(failure),
            { Failed: true } => loc.Format("Playback.SourceFailed", result.Source.Name),
            { Playlists.Count: > 0 } => loc.Text("Playback.ChoosePlaylist"),
            not null when SelectedSource is { Provider: not PlaybackProvider.None } => loc.Text("Playback.NoResults"),
            _ when SelectedSource?.IsBrowserOnly == true => loc.Text("Playback.BrowserSourceHint"),
            not null when SelectedSource?.ChannelId is not null && !HasYouTubeKey => loc.Text("Playback.KeyHint"),
            { Source.BrowserTemplate: not null } => loc.Text("Playback.BrowserSourceHint"),
            not null => loc.Text("Playback.NoResults"),
            _ => null,
        };
    }

    private string ProviderFailureMessage(ProviderAccessException failure) => failure.StatusCode == HttpStatusCode.TooManyRequests
        ? loc.Format("Playback.SourceRateLimited", failure.RetryAt.LocalDateTime)
        : loc.Text("Playback.SourceBrowserRequired");

    public bool HasChannelSearch => SelectedSource is { ChannelId: not null } or { BrowserTemplate: not null };
    public bool HasPlaylists => Playlists.Count > 1 || NeedsTitleConfirmation;
    public bool HasEpisodeChoices => EpisodeChoices.Count > 0;
    public bool CanPlayListedEpisodes => Episodes.Count > 0;
    private bool HasSelectedSourceLookup => _results.Any(result => result.Source == SelectedSource);
    public bool ShowSelectHint => !HasSelectedSourceLookup;

    partial void OnSearchTitleChanged(string value)
    {
        CancelLookup();
        OpenChoiceCommand.Cancel();
        OpenEpisodeWebsiteCommand.Cancel();
        ClearDownloadSelection();
        if (!HasLookedUp)
        {
            return;
        }

        HasLookedUp = false;
        _results = [];
        _loaded.Clear();
        OnSelectedSourceChanged(SelectedSource);
    }

    partial void OnEpisodesChanged(IReadOnlyList<PlaybackEpisode> value) => RefreshChoices();

    private void RefreshChoices() => EpisodeChoices = Episodes.Count == 0
        ? _localChoices
        : Episodes.Select(episode =>
        {
            if (episode.Number is { } number && PlaybackEpisodeTitles.IsNumberOnly(episode.Title, number))
            {
                var local = _localChoices.FirstOrDefault(row => row.Number == number);
                return local is not null ? local with { Episode = episode }
                    : new PlaybackEpisodeChoice(number, loc.Format("Playback.EpisodeFormat", number), episode, ShowNumber: false);
            }

            return new PlaybackEpisodeChoice(episode.Number, episode.Title, episode);
        }).ToArray();

    [RelayCommand]
    private void CancelLookup()
    {
        FindCommand.Cancel();
        RefreshEpisodesCommand.Cancel();
        LoadPlaylistCommand.Cancel();
        LoadPresetEpisodesCommand.Cancel();
    }

    public void ClosePlaybackPanel()
    {
        CancelLookup();
        OpenChoiceCommand.Cancel();
        OpenEpisodeWebsiteCommand.Cancel();
        CancelSeasonDownload();
        DismissToast();
        downloadLauncher.Close(this);
    }

    [RelayCommand]
    private async Task LoadPresetEpisodesAsync(CancellationToken ct)
    {
        var sources = Sources.Where(source => source.IsPreset && source.AutoLoadEpisodes
            && (SourcePreference == _automatic || source == SourcePreference)).ToArray();
        if (sources.Length == 0 || !Enabled || string.IsNullOrWhiteSpace(SearchTitle) || IsBusy)
        {
            return;
        }

        IsLoadingPresets = true;
        var networkSources = sources.Where(source => !UsesSavedPreset(source)).ToArray();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            if (LibraryLookupId is { } id)
            {
                foreach (var source in sources.Where(UsesSavedPreset))
                {
                    var saved = await catalog.GetSavedEpisodesAsync(source, id, _libraryTitle, _knownAliases,
                        freshOnly: true, deadline.Token);
                    deadline.Token.ThrowIfCancellationRequested();
                    if (saved is not null)
                    {
                        ApplyLookupResults([saved]);
                    }
                }
            }

            foreach (var group in networkSources.Chunk(3))
            {
                await LookupAsync(group, deadline.Token, reuseRecent: true);
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            if (!ct.IsCancellationRequested)
            {
                ApplyLookupResults(networkSources.Select(source => new PlaybackResult(source, [], [], Failed: true)).ToArray());
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning("Preset episode lookup failed: {Failure}", ex.GetType().Name);
            if (!ct.IsCancellationRequested)
            {
                ApplyLookupResults(networkSources.Select(source => new PlaybackResult(source, [], [], Failed: true)).ToArray());
            }
        }
        finally
        {
            IsLoadingPresets = false;
        }
    }

    private static bool UsesSavedPreset(PlaybackSource source)
        => source.Provider is PlaybackProvider.Xifan or PlaybackProvider.Girigiri;

    private async Task<bool> LookupAsync(IReadOnlyList<PlaybackSource> sources, CancellationToken ct, bool reuseRecent = false,
        bool allowBrowserRetry = false, bool forceRefresh = false)
    {
        var title = SearchTitle.Trim();
        var libraryId = LibraryLookupId;
        var aliases = title == _libraryTitle ? _knownAliases : [];
        var results = await Task.Run(() => catalog.SearchAsync(sources, title, ct, aliases, libraryId,
            reuseRecent, allowBrowserRetry, forceRefresh), ct).WaitAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (forceRefresh)
        {
            foreach (var result in results)
            {
                _loaded.Remove(result.Source);
            }
        }
        ApplyLookupResults(results);
        return results.Any(result => result.Episodes.Count > 0);
    }

    private int? LibraryLookupId => _mediaId > 0 && SearchTitle.Trim() == _libraryTitle ? _mediaId : null;

    private void ApplyLookupResults(IReadOnlyList<PlaybackResult> results)
    {
        _results = results.Concat(_results).DistinctBy(result => result.Source).ToArray();
        HasLookedUp = true;
        SelectSource(SourcePreference == _automatic ? BestSource() : SourcePreference ?? BestSource());
    }

    [RelayCommand]
    private Task FindAsync(CancellationToken ct) => FindCoreAsync(forceRefresh: false, ct);

    [RelayCommand]
    private Task RefreshEpisodesAsync(CancellationToken ct) => FindCoreAsync(forceRefresh: true, ct);

    private async Task FindCoreAsync(bool forceRefresh, CancellationToken ct)
    {
        if (IsBusy || IsInspectingQualities)
        {
            return;
        }

        DismissToast();
        LoadPresetEpisodesCommand.Cancel();
        if (string.IsNullOrWhiteSpace(SearchTitle))
        {
            Message = loc.Text("Playback.EnterTitle");
            return;
        }

        IsBusy = true;
        var selected = SourcePreference is { } source && source != _automatic ? source : null;
        var candidates = Sources.Where(candidate => !candidate.IsBrowserOnly).ToArray();
        var automatic = candidates.Any(candidate => candidate.IsPreset)
            ? candidates.Where(candidate => candidate.IsPreset).Take(2).ToArray()
            : candidates.Take(2).ToArray();
        var slowSearch = selected?.Provider == PlaybackProvider.Girigiri
            || selected is null && automatic.Any(candidate => candidate.Provider == PlaybackProvider.Girigiri);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(slowSearch ? PlaybackCatalog.GirigiriSearchTimeout + TimeSpan.FromSeconds(12) : TimeSpan.FromSeconds(20));
        try
        {
            if (!await ConfirmEnabledAsync())
            {
                return;
            }
            if (selected is not null)
            {
                await LookupAsync([selected], deadline.Token, reuseRecent: true, allowBrowserRetry: true, forceRefresh: forceRefresh);
                return;
            }

            // Sources are already ordered with presets first. Leave the rest for an explicit switch.
            foreach (var candidate in automatic)
            {
                if (await LookupAsync([candidate], deadline.Token, reuseRecent: true, forceRefresh: forceRefresh))
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            if (!ct.IsCancellationRequested && Episodes.Count == 0)
            {
                Message = loc.Text("Playback.SourceLookupTimedOut");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LoadPlaylistAsync(CancellationToken ct)
    {
        if (SelectedSource is not { } source || SelectedPlaylist is not { } playlist
            || Episodes.Count > 0 || !await ConfirmEnabledAsync())
        {
            return;
        }

        IsBusy = true;
        try
        {
            ClearDownloadSelection();
            var episodes = await catalog.GetPlaylistAsync(source, playlist, ct);
            ct.ThrowIfCancellationRequested();
            _loaded[source] = (playlist, episodes);
            Episodes = episodes;
            NeedsTitleConfirmation = false;
            Message = episodes.Count > 0 ? EpisodeMessage(source) : loc.Text("Playback.NoResults");
            if (episodes.Count > 0 && _mediaId > 0 && SearchTitle.Trim() == _libraryTitle)
            {
                try
                {
                    await catalog.RememberPlaylistAsync(_mediaId, source, playlist, ct, _libraryTitle, _knownAliases, episodes);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger?.LogWarning("Could not remember the selected playlist: {Failure}", ex.GetType().Name);
                }
            }
        }
        catch (ProviderAccessException ex) when (!ct.IsCancellationRequested)
        {
            Message = ProviderFailureMessage(ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException
                                   or InvalidOperationException or RegexMatchTimeoutException or OperationCanceledException)
        {
            if (!ct.IsCancellationRequested)
            {
                Message = loc.Format("Playback.SourceFailed", source.Name);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private Task OpenChannelAsync() => OpenAsync(SelectedSource?.BuildBrowserLink(SearchTitle.Trim()));

    [RelayCommand]
    private async Task OpenChoiceAsync(PlaybackEpisodeChoice? choice, CancellationToken ct)
    {
        if (choice is null || IsBusy || !Enabled || ct.IsCancellationRequested)
        {
            return;
        }

        if (ResolveEpisodeChoice(choice) is { } episode)
        {
            DismissToast();
            await OpenEpisodeAsync(episode);
        }
    }

    [RelayCommand]
    private async Task OpenEpisodeWebsiteAsync(PlaybackEpisodeChoice? choice, CancellationToken ct)
    {
        if (choice is null || !Enabled || ct.IsCancellationRequested)
        {
            return;
        }

        var episode = FindEpisodeChoice(choice, Episodes);
        if (episode is null && !NeedsTitleConfirmation && SelectedSource is { } source && LibraryLookupId is { } id)
        {
            try
            {
                var saved = await catalog.GetSavedEpisodesAsync(source, id, _libraryTitle, _knownAliases, freshOnly: false, ct);
                if (ct.IsCancellationRequested || SelectedSource != source)
                {
                    return;
                }
                episode = saved is null ? null : FindEpisodeChoice(choice, saved.Episodes);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
        }
        if (episode is null)
        {
            ShowToast("Playback.EpisodeWebsiteNeedsLookup");
            return;
        }
        if (PlaybackCatalog.TryHttpsUrl(episode.Url.OriginalString) is not { } page
            || PlaybackCatalog.IsDirectMedia(page)
            || episode.NativeStreams.Any(stream => stream.Provider == PlaybackProvider.None && stream.Url == page))
        {
            ShowToast("Playback.EpisodeWebsiteUnavailable");
            return;
        }
        DismissToast();
        await OpenAsync(page, ct);
    }

    private PlaybackEpisode? ResolveEpisodeChoice(PlaybackEpisodeChoice choice)
    {
        if (!HasSelectedSourceLookup)
        {
            ShowToast(IsLoadingPresets ? "Playback.PresetLoading" : "Playback.FindRequired");
            return null;
        }

        if (NeedsTitleConfirmation)
        {
            ShowToast("Playback.EpisodesNotLoaded");
            return null;
        }

        if (FindEpisodeChoice(choice, Episodes) is { } episode)
        {
            return episode;
        }
        ShowToast(Episodes.Count == 0 ? "Playback.EpisodesNotLoaded" : "Playback.EpisodeNotMatched");
        return null;
    }

    private static PlaybackEpisode? FindEpisodeChoice(PlaybackEpisodeChoice choice, IReadOnlyList<PlaybackEpisode> episodes)
    {
        if (choice.Episode is { } episode && episodes.Contains(episode))
        {
            return episode;
        }
        var matches = episodes.Where(candidate => candidate.Number == choice.Number).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private void ShowToast(string key)
    {
        ToastMessage = loc.Text(key);
        _ = DismissToastAfterDelayAsync(++_toastSequence);
    }

    private async Task DismissToastAfterDelayAsync(int sequence)
    {
        await Task.Delay(TimeSpan.FromSeconds(4));
        if (sequence == _toastSequence)
        {
            DismissToast();
        }
    }

    private void DismissToast()
    {
        _toastSequence++;
        ToastMessage = null;
    }

    [RelayCommand]
    private Task OpenEpisodeAsync(PlaybackEpisode? episode)
    {
        if (episode is { CanPlayInApp: true } && SelectedSource is { } source)
        {
            return OpenNativeAsync(BuildOnlineQueue(source, SearchTitle), episode);
        }

        return OpenAsync(episode?.Url);
    }

    private NativePlaybackQueue BuildOnlineQueue(PlaybackSource source, string title, bool includeOtherEpisodes = false)
    {
        var alternatives = _results.Select(result => _loaded.TryGetValue(result.Source, out var loaded)
            ? result with { Episodes = loaded.Episodes, LoadedPlaylist = loaded.Playlist } : result).ToArray();
        var presets = includeOtherEpisodes ? [] : Sources;
        var queue = NativePlaybackQueues.Create(title, source, Episodes, alternatives, includeOtherEpisodes, presets);
        var knownTitles = _localChoices.Where(choice => choice.Number is not null && choice.ShowNumber)
            .ToDictionary(choice => choice.Number!.Value, choice => choice.Title);
        return queue with
        {
            LookupAliases = title == _libraryTitle ? _knownAliases : [],
            LibraryId = title == _libraryTitle && _mediaId > 0 ? _mediaId : null,
            Entries = queue.Entries.Select(entry => entry.Episode.Number is { } number
                ? entry with { ResolvedTitle = PlaybackEpisodeTitles.Find(entry.Episode, knownTitles, alternatives)
                    ?? loc.Format("Playback.EpisodeFormat", number) }
                : entry).ToArray(),
        };
    }

    [RelayCommand]
    private Task OpenManualLinkAsync()
    {
        var url = PlaybackCatalog.TryHttpsUrl(ManualUrl.Trim());
        if (url is not null && PlaybackCatalog.IsDirectMedia(url))
        {
            var title = string.IsNullOrWhiteSpace(SearchTitle) ? loc.Text("Player.Manual") : SearchTitle;
            var episode = new PlaybackEpisode(title, url);
            var source = new PlaybackSource(loc.Text("Player.Manual"), null, null);
            return OpenNativeAsync(NativePlaybackQueues.Create(title, source, [episode], []), episode);
        }

        return OpenAsync(url);
    }

    private async Task OpenNativeAsync(NativePlaybackQueue queue, PlaybackEpisode episode)
    {
        if (!await ConfirmEnabledAsync())
        {
            return;
        }

        if (!await native.OpenAsync(queue, episode))
        {
            Message = loc.Text("Player.NoLine");
        }
    }

    private async Task OpenAsync(Uri? uri, CancellationToken ct = default)
    {
        if (!await ConfirmEnabledAsync() || ct.IsCancellationRequested)
        {
            return;
        }

        if (uri is null)
        {
            Message = loc.Text("Playback.InvalidLink");
            return;
        }

        try
        {
            if (!await launcher.OpenAsync(uri))
            {
                Message = loc.Text("Playback.OpenFailed");
            }
        }
        catch (Win32Exception)
        {
            Message = loc.Text("Playback.OpenFailed");
        }
        catch (InvalidOperationException)
        {
            Message = loc.Text("Playback.OpenFailed");
        }
    }

    private async Task<bool> ConfirmEnabledAsync()
    {
        Enabled = await catalog.IsEnabledAsync();
        if (!Enabled)
        {
            Message = loc.Text("Playback.Disabled");
        }

        return Enabled;
    }
}
