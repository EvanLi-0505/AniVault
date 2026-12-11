using System.IO;
using AniVault.Models;
using AniVault.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AniVault.ViewModels;

public sealed record DownloadQuality(int? Height, string Label)
{
    public override string ToString() => Label;
}

public sealed record DownloadEpisodeOption(int? Index, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class PlaybackViewModel
{
    private int _mediaId;
    private string? _offlineFolder;
    private NativePlaybackQueue? _downloadQueue;
    private bool _downloadDefaultsLoaded;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOfflineEpisodes))]
    private IReadOnlyList<OfflineEpisode> _offlineEpisodes = [];
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private double _downloadProgress;
    [ObservableProperty] private bool _isDownloadIndeterminate;
    [ObservableProperty] private string? _downloadNetwork;
    [ObservableProperty] private string? _downloadMessage;
    [ObservableProperty] private bool _isInspectingQualities;
    [ObservableProperty] private bool _createDownloadArchive;
    [ObservableProperty] private IReadOnlyList<DownloadEpisodeOption> _downloadEpisodeOptions = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanArchiveDownload))]
    private DownloadEpisodeOption? _selectedDownloadEpisode;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDownloadQualities))]
    [NotifyPropertyChangedFor(nameof(DownloadQualityHint))]
    private IReadOnlyList<DownloadQuality> _downloadQualities = [];
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmDownloadCommand))]
    private DownloadQuality? _selectedDownloadQuality;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmDownloadCommand))]
    private string? _downloadDestination;

    public string LibraryTitle => _libraryTitle;
    public bool HasOfflineEpisodes => OfflineEpisodes.Count > 0;
    public bool HasDownloadQualities => DownloadQualities.Count > 0;
    public bool CanArchiveDownload => SelectedDownloadEpisode?.Index is null;
    public string DownloadQualityHint => loc.Text(DownloadQualities.Count > 1 ? "Playback.QualityHint" : "Playback.QualityUnknown");

    private void ClearDownloadSelection()
    {
        _downloadQueue = null;
        DownloadQualities = [];
        SelectedDownloadQuality = null;
        DownloadEpisodeOptions = [];
        SelectedDownloadEpisode = null;
    }

    [RelayCommand]
    private async Task OpenDownloadWindowAsync()
    {
        if (settings is not null && !IsDownloading && (!_downloadDefaultsLoaded || !Directory.Exists(DownloadDestination)))
        {
            var defaults = await DownloadDefaults.LoadAsync(settings);
            if (!Directory.Exists(DownloadDestination))
            {
                var last = defaults.ReuseFolder ? await settings.GetAsync(DownloadDefaults.LastFolderKey) : null;
                DownloadDestination = Directory.Exists(last) ? last : Directory.Exists(defaults.Folder) ? defaults.Folder
                    : paths is { IsConfigured: true, DataDirectory: { } root } ? Path.Combine(root, "Downloads") : null;
            }
            if (!_downloadDefaultsLoaded)
            {
                CreateDownloadArchive = defaults.Archive;
            }
            _downloadDefaultsLoaded = true;
        }
        downloadLauncher.Open(this);
    }

    [RelayCommand]
    private void CancelSeasonDownload()
    {
        DownloadSeasonCommand.Cancel();
        ConfirmDownloadCommand.Cancel();
    }

    [RelayCommand]
    private async Task ChooseDownloadFolderAsync()
    {
        var folder = downloadLauncher.PickFolder(loc.Text("Playback.CachePick"), DownloadDestination);
        if (folder is not null)
        {
            DownloadDestination = folder;
            await RememberDownloadFolderAsync(folder);
        }
    }

    private async Task RememberDownloadFolderAsync(string folder)
    {
        try
        {
            if (settings is not null && (await DownloadDefaults.LoadAsync(settings)).ReuseFolder)
            {
                await settings.SetAsync(DownloadDefaults.LastFolderKey, folder);
            }
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Failed to remember the selected download folder.");
        }
    }

    private async Task RefreshOfflineAsync()
    {
        var season = _mediaId > 0 ? await cache.LoadAsync(_mediaId) : new OfflineSeason(null, []);
        _offlineFolder = season.Folder;
        OfflineEpisodes = season.Episodes;
    }

    [RelayCommand]
    private async Task DownloadSeasonAsync(CancellationToken ct)
    {
        if (IsBusy || IsDownloading || _mediaId <= 0 || !await ConfirmEnabledAsync())
        {
            return;
        }

        ClearDownloadSelection();
        DownloadMessage = null;
        if (!HasLookedUp)
        {
            await FindAsync(ct);
        }
        if (ct.IsCancellationRequested)
        {
            DownloadMessage = loc.Text("Playback.CacheCanceled");
            return;
        }

        if (SelectedSource is not { } source || Episodes.Count == 0)
        {
            DownloadMessage = loc.Text("Playback.CacheChooseSource");
            return;
        }

        var queue = BuildOnlineQueue(source, _libraryTitle, includeOtherEpisodes: true);
        if (!queue.Entries.Any(entry => entry.Lines.Count > 0))
        {
            DownloadMessage = loc.Text("Playback.CacheNoDownload");
            return;
        }

        IsInspectingQualities = true;
        try
        {
            var heights = await cache.ProbeQualitiesAsync(queue, ct);
            ct.ThrowIfCancellationRequested();
            _downloadQueue = queue;
            DownloadEpisodeOptions = [new(null, loc.Text("Playback.DownloadAllEpisodes")),
                .. queue.Entries.Select((entry, index) => (entry, index))
                    .Where(item => item.entry.Lines.Count > 0)
                    .Select(item => new DownloadEpisodeOption(item.index, item.entry.DisplayTitle))];
            SelectedDownloadEpisode = DownloadEpisodeOptions[0];
            DownloadQualities = [new(null, loc.Text("Playback.QualityAuto")),
                .. heights.Select(height => new DownloadQuality(height, $"{height}p"))];
            SelectedDownloadQuality = DownloadQualities[0];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            DownloadMessage = loc.Text("Playback.CacheCanceled");
        }
        finally
        {
            IsInspectingQualities = false;
        }
    }

    private bool CanConfirmDownload() => SelectedDownloadQuality is not null && DownloadDestination is not null;

    [RelayCommand(CanExecute = nameof(CanConfirmDownload))]
    private async Task ConfirmDownloadAsync(CancellationToken ct)
    {
        if (IsBusy || IsDownloading || _mediaId <= 0 || _downloadQueue is not { } queue
            || SelectedDownloadQuality is not { } quality || DownloadDestination is not { } folder
            || !await ConfirmEnabledAsync())
        {
            return;
        }

        var single = SelectedDownloadEpisode?.Index;
        queue = queue with { DownloadEntryIndex = single };
        DownloadProgress = 0;
        DownloadNetwork = null;
        IsDownloadIndeterminate = true;
        DownloadMessage = loc.Text("Playback.CacheStarting");
        IsDownloading = true;
        var missing = single is not null ? 0 : queue.Entries.All(entry => entry.Episode.Number is > 0)
            ? _localChoices.Select(choice => choice.Number).Except(queue.Entries.Select(entry => entry.Episode.Number)).Count()
            : Math.Max(0, _localChoices.Count - queue.Entries.Count);
        try
        {
            var progress = new Progress<PlaybackCacheProgress>(state =>
            {
                if (IsDownloading)
                {
                    DownloadProgress = state.Total > 0 ? (state.Finished + (state.EpisodeFraction ?? 0)) * 100.0 / state.Total : 0;
                    IsDownloadIndeterminate = !state.IsArchiving && state.Finished < state.Total && state.EpisodeFraction is null;
                    DownloadNetwork = state.BytesReceived > 0
                        ? loc.Format("Playback.DownloadNetwork", state.BytesReceived / 1048576d, state.BytesPerSecond / 1024d)
                        : null;
                    DownloadMessage = state.IsArchiving ? loc.Text("Playback.CacheArchiving")
                        : loc.Format("Playback.CacheProgress", state.Finished, state.Total, state.Episode);
                }
            });
            var makeArchive = single is null && CreateDownloadArchive;
            var outcome = await cache.DownloadAsync(_mediaId, folder, queue, progress, ct, quality.Height,
                makeArchive && missing == 0);
            DownloadMessage = loc.Format("Playback.CacheSummary", outcome.Saved, outcome.AlreadySaved, outcome.Unavailable + missing);
            if (outcome.PausedBy is { } failure)
            {
                DownloadMessage += Environment.NewLine + loc.Format("Playback.CachePaused", ProviderFailureMessage(failure));
                return;
            }
            if (makeArchive)
            {
                DownloadMessage += Environment.NewLine + (outcome.ArchivePath is { } archive
                    ? loc.Format("Playback.CacheArchiveSaved", archive)
                    : loc.Text(outcome.ArchiveFailed ? "Playback.CacheArchiveFailed" : "Playback.CacheArchiveIncomplete"));
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            DownloadMessage = loc.Text("Playback.CacheCanceled");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            DownloadMessage = loc.Text("Playback.CacheFailed");
        }
        finally
        {
            IsDownloading = false;
            await RefreshOfflineAsync();
        }
    }

    [RelayCommand]
    private async Task OpenOfflineEpisodeAsync(OfflineEpisode? episode)
    {
        if (episode is null)
        {
            return;
        }

        await RefreshOfflineAsync();
        var queue = NativePlaybackQueues.FromOffline(_libraryTitle, loc.Text("Playback.CacheOffline"), OfflineEpisodes);
        var selected = queue.Entries.FirstOrDefault(item => item.Episode.Url.LocalPath == episode.Path);
        if (selected is null || !await native.OpenAsync(queue, selected.Episode))
        {
            DownloadMessage = loc.Text("Playback.CacheMissing");
        }
    }
}
