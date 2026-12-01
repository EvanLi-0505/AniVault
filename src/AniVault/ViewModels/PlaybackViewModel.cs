using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using AniVault.Playback;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AniVault.ViewModels;

public sealed partial class PlaybackViewModel(
    IPlaybackCatalog catalog, IPlaybackLauncher launcher, INativePlaybackLauncher native, ILocalizationService loc) : ViewModelBase
{
    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private string _searchTitle = string.Empty;
    [ObservableProperty] private string? _message;
    [ObservableProperty] private bool _hasYouTubeKey;
    [ObservableProperty] private IReadOnlyList<PlaybackSource> _sources = [];
    [ObservableProperty] private PlaybackSource? _selectedSource;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPlaylists))]
    private IReadOnlyList<PlaybackPlaylist> _playlists = [];
    [ObservableProperty] private PlaybackPlaylist? _selectedPlaylist;
    [ObservableProperty] private IReadOnlyList<PlaybackEpisode> _episodes = [];
    [ObservableProperty] private string _manualUrl = string.Empty;

    private IReadOnlyList<PlaybackResult> _results = [];
    private readonly Dictionary<PlaybackSource, (PlaybackPlaylist Playlist, IReadOnlyList<PlaybackEpisode> Episodes)> _loaded = new();

    public async Task LoadAsync(string title)
    {
        CancelLookup();
        _results = [];
        _loaded.Clear();
        Enabled = await catalog.IsEnabledAsync();
        SearchTitle = title;
        Sources = (await catalog.GetSourcesAsync())
            .Select(source => source.NameKey is { } key ? source with { Name = loc.Text(key) } : source)
            .ToArray();
        HasYouTubeKey = await catalog.HasYouTubeKeyAsync();
        SelectedSource = Sources.FirstOrDefault();
        OnSelectedSourceChanged(SelectedSource);
    }

    partial void OnSelectedSourceChanged(PlaybackSource? value)
    {
        var result = _results.FirstOrDefault(r => r.Source == value);
        Playlists = result?.Playlists ?? [];
        SelectedPlaylist = value is not null && _loaded.TryGetValue(value, out var loaded)
            ? loaded.Playlist : result?.LoadedPlaylist ?? Playlists.FirstOrDefault();
        UpdateEpisodes(result);
        OnPropertyChanged(nameof(HasChannelSearch));
    }

    partial void OnSelectedPlaylistChanged(PlaybackPlaylist? value)
        => UpdateEpisodes(_results.FirstOrDefault(r => r.Source == SelectedSource));

    private void UpdateEpisodes(PlaybackResult? result)
    {
        if (SelectedSource is { } source && _loaded.TryGetValue(source, out var loaded)
            && loaded.Playlist == SelectedPlaylist)
        {
            Episodes = loaded.Episodes;
            Message = Episodes.Count > 0 ? null : loc.Text("Playback.NoResults");
            return;
        }

        Episodes = result is not null && (result.Source.ChannelId is null || result.LoadedPlaylist == SelectedPlaylist)
            ? result.Episodes : [];
        Message = result switch
        {
            _ when Episodes.Count > 0 => null,
            { Failed: true } => loc.Text("Playback.SourceFailed"),
            { Playlists.Count: > 0 } => loc.Text("Playback.ChoosePlaylist"),
            not null when SelectedSource?.ChannelId is not null && !HasYouTubeKey => loc.Text("Playback.KeyHint"),
            { Source.BrowserTemplate: not null } => loc.Text("Playback.BrowserSourceHint"),
            not null => loc.Text("Playback.NoResults"),
            _ => null,
        };
    }

    public bool HasChannelSearch => SelectedSource is { ChannelId: not null } or { BrowserTemplate: not null };
    public bool HasPlaylists => Playlists.Count > 0;

    [RelayCommand]
    private void CancelLookup()
    {
        FindCommand.Cancel();
        LoadPlaylistCommand.Cancel();
    }

    [RelayCommand]
    private async Task FindAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(SearchTitle))
        {
            Message = loc.Text("Playback.EnterTitle");
            return;
        }

        if (!await ConfirmEnabledAsync())
        {
            return;
        }

        IsBusy = true;
        try
        {
            var results = await catalog.SearchAsync(Sources, SearchTitle.Trim(), ct);
            ct.ThrowIfCancellationRequested();
            _results = results;
            _loaded.Clear();
            var best = _results.FirstOrDefault(r => r.Episodes.Count > 0)
                ?? _results.FirstOrDefault(r => r.Playlists.Count > 0);
            var source = best?.Source ?? SelectedSource ?? Sources.FirstOrDefault();
            if (source == SelectedSource)
            {
                OnSelectedSourceChanged(source);
            }
            else
            {
                SelectedSource = source;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task LoadPlaylistAsync(CancellationToken ct)
    {
        if (SelectedSource is not { } source || SelectedPlaylist is not { } playlist || !await ConfirmEnabledAsync())
        {
            return;
        }

        IsBusy = true;
        try
        {
            var episodes = await catalog.GetPlaylistAsync(playlist, ct);
            ct.ThrowIfCancellationRequested();
            _loaded[source] = (playlist, episodes);
            Episodes = episodes;
            Message = episodes.Count > 0 ? null : loc.Text("Playback.NoResults");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or InvalidOperationException or OperationCanceledException)
        {
            if (!ct.IsCancellationRequested)
            {
                Message = loc.Text("Playback.SourceFailed");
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
    private Task OpenEpisodeAsync(PlaybackEpisode? episode)
    {
        if (episode is { CanPlayInApp: true } && SelectedSource is { } source)
        {
            return OpenNativeAsync(NativePlaybackQueues.Create(SearchTitle, source, Episodes, _results), episode);
        }

        return OpenAsync(episode?.Url);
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

    private async Task OpenAsync(Uri? uri)
    {
        if (!await ConfirmEnabledAsync())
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
