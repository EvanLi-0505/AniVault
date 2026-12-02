using System.IO;
using AniVault.Playback;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AniVault.ViewModels;

public sealed record DownloadQuality(int? Height, string Label)
{
    public override string ToString() => Label;
}

public sealed partial class PlaybackViewModel
{
    private int _mediaId;
    private string? _offlineFolder;
    private NativePlaybackQueue? _downloadQueue;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOfflineEpisodes))]
    private IReadOnlyList<OfflineEpisode> _offlineEpisodes = [];
    [ObservableProperty] private bool _isDownloading;
    [ObservableProperty] private double _downloadProgress;
    [ObservableProperty] private string? _downloadMessage;
    [ObservableProperty] private bool _isInspectingQualities;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDownloadQualities))]
    [NotifyPropertyChangedFor(nameof(DownloadQualityHint))]
    private IReadOnlyList<DownloadQuality> _downloadQualities = [];
    [ObservableProperty] private DownloadQuality? _selectedDownloadQuality;

    public bool HasOfflineEpisodes => OfflineEpisodes.Count > 0;
    public bool HasDownloadQualities => DownloadQualities.Count > 0;
    public string DownloadQualityHint => loc.Text(DownloadQualities.Count > 1 ? "Playback.QualityHint" : "Playback.QualityUnknown");

    [RelayCommand]
    private void ClearDownloadSelection()
    {
        _downloadQueue = null;
        DownloadQualities = [];
        SelectedDownloadQuality = null;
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
        if (!HasLookedUp)
        {
            await FindCommand.ExecuteAsync(null);
        }
        if (ct.IsCancellationRequested)
        {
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

        DownloadMessage = null;
        IsInspectingQualities = true;
        try
        {
            var heights = await cache.ProbeQualitiesAsync(queue, ct);
            ct.ThrowIfCancellationRequested();
            _downloadQueue = queue;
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

    [RelayCommand]
    private async Task ConfirmDownloadAsync(CancellationToken ct)
    {
        if (IsBusy || IsDownloading || _mediaId <= 0 || _downloadQueue is not { } queue
            || SelectedDownloadQuality is not { } quality || !await ConfirmEnabledAsync())
        {
            return;
        }

        var folder = dialogs.PickFolder(loc.Text("Playback.CachePick"),
            _offlineFolder is null ? null : Path.GetDirectoryName(_offlineFolder));
        if (folder is null)
        {
            return;
        }

        ClearDownloadSelection();
        DownloadProgress = 0;
        DownloadMessage = loc.Text("Playback.CacheStarting");
        IsDownloading = true;
        var missing = queue.Entries.All(entry => entry.Episode.Number is > 0)
            ? _localChoices.Select(choice => choice.Number).Except(queue.Entries.Select(entry => entry.Episode.Number)).Count()
            : 0;
        try
        {
            var progress = new Progress<PlaybackCacheProgress>(state =>
            {
                if (IsDownloading)
                {
                    DownloadProgress = state.Finished * 100.0 / state.Total;
                    DownloadMessage = loc.Format("Playback.CacheProgress", state.Finished, state.Total, state.Episode);
                }
            });
            var outcome = await cache.DownloadAsync(_mediaId, folder, queue, progress, ct, quality.Height);
            DownloadMessage = loc.Format("Playback.CacheSummary", outcome.Saved, outcome.AlreadySaved, outcome.Unavailable + missing);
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
