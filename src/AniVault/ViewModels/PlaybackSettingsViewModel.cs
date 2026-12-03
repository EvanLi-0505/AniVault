using System.Collections.ObjectModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using AniVault.Playback;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AniVault.ViewModels;

public sealed record BuiltInSourceChoice(BuiltInPlaybackSource Source, string Name)
{
    public string? OriginalUrl => Source.Original.BrowserAddressTemplate;
    public string? OriginalApi => Source.Original.ApiOrigin;
    public bool HasApi => OriginalApi is not null;
    public override string ToString() => Name;
}

public sealed partial class PlaybackSettingsViewModel(
    IPlaybackCatalog catalog, IDialogService dialogs, ILocalizationService loc) : ViewModelBase
{
    public ObservableCollection<CustomPlaybackSource> CustomSources { get; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAutoLoadCustom))]
    [NotifyPropertyChangedFor(nameof(HasSelectedCustom))]
    private CustomPlaybackSource? _selectedSource;
    [ObservableProperty] private bool _hasYouTubeKey;
    [ObservableProperty] private string? _message;
    [ObservableProperty] private IReadOnlyList<BuiltInSourceChoice> _builtInSources = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAutoLoadBuiltIn))]
    private BuiltInSourceChoice? _selectedBuiltIn;
    [ObservableProperty] private string _siteAddress = string.Empty;
    [ObservableProperty] private string _apiAddress = string.Empty;
    [ObservableProperty] private bool _sourceEnabled;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAutoLoadBuiltIn))]
    private bool _builtInPreset;
    [ObservableProperty] private bool _builtInAutoLoad;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAutoLoadCustom))]
    private bool _customPreset;
    [ObservableProperty] private bool _customAutoLoad;
    [ObservableProperty] private string? _builtInMessage;
    [ObservableProperty] private IReadOnlyList<CustomPlaybackSource> _subscriptionSources = [];
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddSubscriptionSourceCommand))]
    private CustomPlaybackSource? _selectedSubscriptionSource;
    [ObservableProperty] private string? _subscriptionMessage;

    [RelayCommand]
    private async Task LoadSubscriptionAsync(string catalogId, CancellationToken ct)
    {
        SubscriptionSources = [];
        SelectedSubscriptionSource = null;
        if (!await catalog.IsEnabledAsync())
        {
            SubscriptionMessage = loc.Text("Playback.Disabled");
            return;
        }
        SubscriptionMessage = loc.Text("Playback.SubscriptionLoading");
        try
        {
            var sources = await catalog.LoadSubscriptionAsync(catalogId, ct);
            SubscriptionSources = sources.Where(source => !CustomSources.Any(existing => existing.UrlTemplate == source.UrlTemplate)).ToArray();
            SelectedSubscriptionSource = SubscriptionSources.FirstOrDefault();
            SubscriptionMessage = SubscriptionSources.Count == 0 ? loc.Text("Playback.SubscriptionEmpty")
                : loc.Format("Playback.SubscriptionCount", SubscriptionSources.Count);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException)
        {
            SubscriptionMessage = loc.Text("Playback.SubscriptionFailed");
        }
    }

    private bool CanAddSubscriptionSource() => SelectedSubscriptionSource is not null;

    [RelayCommand(CanExecute = nameof(CanAddSubscriptionSource))]
    private async Task AddSubscriptionSourceAsync()
    {
        if (SelectedSubscriptionSource is not { } source)
        {
            return;
        }
        var existing = await catalog.GetCustomSourcesAsync();
        if (existing.Count >= 8)
        {
            SubscriptionMessage = loc.Text("Playback.SourceLimit");
            return;
        }
        if (!existing.Any(item => item.UrlTemplate == source.UrlTemplate))
        {
            await catalog.SaveCustomSourcesAsync([.. existing, source]);
            await LoadAsync();
            SelectedSource = CustomSources.FirstOrDefault(item => item == source);
        }
        SubscriptionSources = SubscriptionSources.Where(item => item != source).ToArray();
        SelectedSubscriptionSource = SubscriptionSources.FirstOrDefault();
        SubscriptionMessage = loc.Text("Playback.SourcesSaved");
    }

    public override async Task LoadAsync()
    {
        await LoadBuiltInsAsync(SelectedBuiltIn?.Source.Id);
        CustomSources.Clear();
        foreach (var source in await catalog.GetCustomSourcesAsync())
        {
            CustomSources.Add(source);
        }

        SelectedSource = CustomSources.FirstOrDefault();
        HasYouTubeKey = await catalog.HasYouTubeKeyAsync();
    }

    private async Task LoadBuiltInsAsync(string? selectedId)
    {
        BuiltInSources = (await catalog.GetBuiltInSourcesAsync()).Select(source =>
        {
            var name = source.Original.NameKey is { } key ? loc.Text(key) : source.Original.Name;
            return new BuiltInSourceChoice(source, source.Enabled ? name : loc.Format("Playback.DisabledSourceFormat", name));
        }).ToArray();
        SelectedBuiltIn = BuiltInSources.FirstOrDefault(item => item.Source.Id == selectedId) ?? BuiltInSources.FirstOrDefault();
    }

    partial void OnSelectedBuiltInChanged(BuiltInSourceChoice? value)
    {
        SiteAddress = value is null ? string.Empty : EditableAddress(value.Source.Current) ?? string.Empty;
        ApiAddress = value?.Source.Current.ApiOrigin ?? string.Empty;
        SourceEnabled = value?.Source.Enabled == true;
        BuiltInPreset = value?.Source.Current.IsPreset == true;
        BuiltInAutoLoad = value?.Source.Current.AutoLoadEpisodes == true;
        BuiltInMessage = null;
        OnPropertyChanged(nameof(BuiltInAddressHint));
    }

    partial void OnSelectedSourceChanged(CustomPlaybackSource? value)
    {
        CustomPreset = value?.IsPreset == true;
        CustomAutoLoad = value?.AutoLoadEpisodes == true && CanAutoLoadCustom;
    }

    public bool CanAutoLoadBuiltIn => BuiltInPreset && SelectedBuiltIn is { Source.Current.IsBrowserOnly: false };
    public bool CanAutoLoadCustom => CustomPreset && SelectedSource is { BrowserOnly: false };
    public bool HasSelectedCustom => SelectedSource is not null;

    public string BuiltInAddressHint => loc.Text(SelectedBuiltIn?.Source.Original.Provider == PlaybackProvider.None
        ? "Playback.BrowserOverrideHint" : "Playback.OriginOverrideHint");

    private static string? EditableAddress(PlaybackSource source) => source.Provider == PlaybackProvider.None
        ? source.BrowserAddressTemplate : source.WebsiteOrigin?.AbsoluteUri;

    [RelayCommand]
    private Task SaveBuiltInAsync() => SelectedBuiltIn is { } choice
        ? StoreBuiltInAsync(choice.Source, new BuiltInPlaybackOptions(
            Override(SiteAddress, EditableAddress(choice.Source.Original)),
            Override(ApiAddress, choice.OriginalApi), Disabled: !SourceEnabled,
            IsPreset: BuiltInPreset, AutoLoadEpisodes: BuiltInAutoLoad && CanAutoLoadBuiltIn))
        : Task.CompletedTask;

    [RelayCommand]
    private Task ResetBuiltInAsync() => SelectedBuiltIn is { } choice
        ? StoreBuiltInAsync(choice.Source, new BuiltInPlaybackOptions())
        : Task.CompletedTask;

    private async Task StoreBuiltInAsync(BuiltInPlaybackSource source, BuiltInPlaybackOptions options)
    {
        if (IsBusy)
        {
            return;
        }
        IsBusy = true;
        try
        {
            if (await catalog.SaveBuiltInSourceAsync(source.Id, options))
            {
                await LoadBuiltInsAsync(source.Id);
                BuiltInMessage = loc.Text("Playback.SourcesSaved");
            }
            else
            {
                BuiltInMessage = loc.Text("Playback.InvalidSourceAddress");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string? Override(string value, string? original)
        => string.IsNullOrWhiteSpace(value) || value.Trim() == original ? null : value.Trim();

    [RelayCommand]
    private Task AddSourceAsync() => EditAsync(null, browserOnly: false);

    [RelayCommand]
    private Task AddWebsiteAsync() => EditAsync(null, browserOnly: true);

    [RelayCommand]
    private Task EditSourceAsync() => SelectedSource is { } source ? EditAsync(source, source.BrowserOnly) : Task.CompletedTask;

    [RelayCommand]
    private async Task SaveCustomPresetAsync()
    {
        if (SelectedSource is not { } source)
        {
            return;
        }
        var replacement = source with { IsPreset = CustomPreset, AutoLoadEpisodes = CustomAutoLoad && CanAutoLoadCustom };
        await catalog.SaveCustomSourcesAsync(CustomSources.Select(item => ReferenceEquals(item, source) ? replacement : item).ToArray());
        await LoadAsync();
        SelectedSource = CustomSources.FirstOrDefault(item => item == replacement);
        Message = loc.Text("Playback.SourcesSaved");
    }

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

        var replacement = new CustomPlaybackSource(name.Trim(), url.Trim(), browserOnly,
            original?.IsPreset == true, original?.AutoLoadEpisodes == true);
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
