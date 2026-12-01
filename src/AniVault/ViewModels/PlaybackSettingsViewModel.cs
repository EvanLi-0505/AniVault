using System.Collections.ObjectModel;
using AniVault.Playback;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AniVault.ViewModels;

public sealed partial class PlaybackSettingsViewModel(
    IPlaybackCatalog catalog, IDialogService dialogs, ILocalizationService loc) : ViewModelBase
{
    public ObservableCollection<CustomPlaybackSource> CustomSources { get; } = [];
    [ObservableProperty] private CustomPlaybackSource? _selectedSource;
    [ObservableProperty] private bool _hasYouTubeKey;
    [ObservableProperty] private string? _message;

    public override async Task LoadAsync()
    {
        CustomSources.Clear();
        foreach (var source in await catalog.GetCustomSourcesAsync())
        {
            CustomSources.Add(source);
        }

        SelectedSource = CustomSources.FirstOrDefault();
        HasYouTubeKey = await catalog.HasYouTubeKeyAsync();
    }

    [RelayCommand]
    private Task AddSourceAsync() => EditAsync(null, browserOnly: false);

    [RelayCommand]
    private Task AddWebsiteAsync() => EditAsync(null, browserOnly: true);

    [RelayCommand]
    private Task EditSourceAsync() => SelectedSource is { } source ? EditAsync(source, source.BrowserOnly) : Task.CompletedTask;

    [RelayCommand]
    private async Task RemoveSourceAsync()
    {
        if (SelectedSource is not { } selected)
        {
            return;
        }

        await catalog.SaveCustomSourcesAsync(CustomSources.Where(s => !ReferenceEquals(s, selected)).ToArray());
        await LoadAsync();
        Message = loc.Text("Playback.SourcesSaved");
    }

    [RelayCommand]
    private async Task SaveYouTubeKeyAsync(string? key)
    {
        if (key is null || !PlaybackCatalog.IsValidYouTubeKey(key.Trim()))
        {
            Message = loc.Text("Playback.EnterKey");
            return;
        }

        await catalog.SaveYouTubeKeyAsync(key);
        HasYouTubeKey = true;
        Message = loc.Text("Playback.KeySaved");
    }

    [RelayCommand]
    private async Task ClearYouTubeKeyAsync()
    {
        await catalog.SaveYouTubeKeyAsync(null);
        HasYouTubeKey = false;
        Message = loc.Text("Playback.KeyCleared");
    }

    private async Task EditAsync(CustomPlaybackSource? original, bool browserOnly)
    {
        if (original is null && CustomSources.Count >= 8)
        {
            Message = loc.Text("Playback.SourceLimit");
            return;
        }

        var name = dialogs.Prompt(loc.Text("Playback.SourceName"), loc.Text("Playback.SourceName"), original?.Name);
        if (name is null)
        {
            return;
        }

        var addressHint = loc.Text(browserOnly ? "Playback.WebsiteHint" : "Playback.TemplateHint");
        var url = dialogs.Prompt(loc.Text("Playback.SourceAddress"), addressHint, original?.UrlTemplate);
        if (url is null)
        {
            return;
        }

        var replacement = new CustomPlaybackSource(name.Trim(), url.Trim(), browserOnly);
        if (!PlaybackCatalog.IsValidSource(replacement))
        {
            Message = addressHint;
            return;
        }

        var sources = CustomSources.ToList();
        if (original is null)
        {
            sources.Add(replacement);
        }
        else
        {
            sources[sources.FindIndex(s => ReferenceEquals(s, original))] = replacement;
        }

        await catalog.SaveCustomSourcesAsync(sources);
        await LoadAsync();
        SelectedSource = CustomSources.FirstOrDefault(s => s == replacement);
        Message = loc.Text("Playback.SourcesSaved");
    }
}
