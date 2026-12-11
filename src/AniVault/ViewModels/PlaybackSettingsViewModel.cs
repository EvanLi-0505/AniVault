using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows.Media;
using AniVault.Metadata;
using AniVault.Playback;
using AniVault.Services;
using AniVault.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AniVault.ViewModels;

public sealed record SourceCardIcon(string Name, ImageSource? Image)
{
    public string Initial => StringInfo.GetNextTextElement(Name);

    internal static SourceCardIcon For(string name, PlaybackSourceCard card)
        => new(name, SourceIconImage.Decode(card.IconPng) ?? SourceIconImage.BundledFor(card.BuiltIn?.Id));
}

internal static class PlaybackSourceDescription
{
    internal static string Capability(PlaybackSource source) => source.IsBrowserOnly ? "Playback.Card.Browser"
        : source.Provider is PlaybackProvider.Xifan or PlaybackProvider.Girigiri
            || WebsiteEpisodes.HasDirectLines(source.Provider) || source.UrlTemplate is not null
                ? "Playback.Card.Native" : "Playback.Card.Episodes";
}

public sealed record SourceCardRow(PlaybackSourceCard Card, string Name, string Subtitle, SourceCardIcon Icon, bool IsDefault)
{
    public bool IsBuiltIn => Card.BuiltIn is not null;
}

public sealed partial class PlaybackSettingsViewModel(IPlaybackCatalog catalog, IDialogService dialogs,
    ILocalizationService loc, ILogger<PlaybackSettingsViewModel> logger, ISourceIconDownloadService sourceIcons) : ViewModelBase
{
    private IReadOnlyList<PlaybackSourceCard> _cards = [];
    private string? _defaultSourceId;
    private PlaybackSourceCard? _editingCard;
    private string? _editIconPng;

    [ObservableProperty] private IReadOnlyList<SourceCardRow> _visibleCards = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHiddenCards))]
    private IReadOnlyList<SourceCardRow> _hiddenCards = [];
    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private bool _hasYouTubeKey;
    [ObservableProperty] private string? _message;
    [ObservableProperty] private string? _editMessage;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditIcon))]
    private string _editName = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditIcon))]
    [NotifyPropertyChangedFor(nameof(HasDraftIcon))]
    private ImageSource? _editIconImage;
    [ObservableProperty] private string _siteAddress = string.Empty;
    [ObservableProperty] private string _apiAddress = string.Empty;
    [ObservableProperty] private bool _sourceEnabled;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAutoLoad))]
    private bool _sourcePreset;
    [ObservableProperty] private bool _sourceAutoLoad;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAutoLoad))]
    [NotifyPropertyChangedFor(nameof(AddressHint))]
    private bool _browserOnly;
    [ObservableProperty] private IReadOnlyList<CustomPlaybackSource> _subscriptionSources = [];
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddSubscriptionSourceCommand))]
    private CustomPlaybackSource? _selectedSubscriptionSource;
    [ObservableProperty] private string? _subscriptionMessage;

    public bool HasHiddenCards => HiddenCards.Count > 0;
    public bool EditingCustom => _editingCard?.BuiltIn is null;
    public bool EditingBuiltIn => !EditingCustom;
    public bool CanChangeBrowserMode => _editingCard?.AnimeFlowKey is null;
    public string EditorTitle => _editingCard is { } card ? DisplayName(card.Source) : loc.Text("Playback.AddSource");
    public SourceCardIcon EditIcon => new(EditName, EditIconImage);
    public bool HasDraftIcon => _editIconPng is not null;
    public string? OriginalUrl => _editingCard?.BuiltIn?.Original.BrowserAddressTemplate;
    public string? OriginalApi => _editingCard?.BuiltIn?.Original.ApiOrigin;
    private PlaybackSourceReference? EditorReference => PlaybackSourceReference.For(_editingCard?.BuiltIn?.Id);
    public string? ReferenceIconUrl => EditorReference?.IconUrl;
    public string? ReferenceSearchUrl => EditorReference?.BrowserSearch;
    public bool HasApi => OriginalApi is not null;
    public bool CanAutoLoad => SourcePreset && !BrowserOnly;
    public string AddressHint => loc.Text(EditingCustom
        ? BrowserOnly ? "Playback.WebsiteHint" : "Playback.TemplateHint"
        : _editingCard?.Source.Provider == PlaybackProvider.None ? "Playback.BrowserOverrideHint" : "Playback.OriginOverrideHint");

    public override async Task LoadAsync()
    {
        _cards = await catalog.GetSourceCardsAsync();
        _defaultSourceId = await catalog.GetDefaultSourceIdAsync();
        RefreshLabels();
        HasYouTubeKey = await catalog.HasYouTubeKeyAsync();
    }

    public void RefreshLabels()
    {
        VisibleCards = _cards.Where(card => card.BuiltIn?.Hidden != true).Select(ToRow).ToArray();
        HiddenCards = _cards.Where(card => card.BuiltIn?.Hidden == true).Select(ToRow).ToArray();
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(AddressHint));
        foreach (var row in AnimeFlowRows)
        {
            row.RefreshLabels();
        }
    }

    private SourceCardRow ToRow(PlaybackSourceCard card)
    {
        var source = card.Source;
        var isDefault = card.Enabled && card.Id == _defaultSourceId;
        var state = isDefault ? "Playback.Card.Default"
            : card.BuiltIn?.Hidden == true ? "Playback.Card.Hidden"
            : !card.Enabled ? "Playback.Card.Disabled"
            : source.IsPreset ? "Playback.SourcePreset" : "Playback.Card.Enabled";
        var name = DisplayName(source);
        var subtitle = loc.Text(PlaybackSourceDescription.Capability(source)) + "  ·  " + loc.Text(state);
        return new(card, name, subtitle, SourceCardIcon.For(name, card), isDefault);
    }

    private string DisplayName(PlaybackSource source)
        => source.NameKey is { } key ? loc.Text(key) : source.Name;

    [RelayCommand]
    private void OpenEditor(SourceCardRow row) => BeginEdit(row.Card, row.Card.Custom);

    [RelayCommand]
    private void AddSource() => BeginEdit(null, new(string.Empty, string.Empty));

    [RelayCommand]
    private void AddWebsite() => BeginEdit(null, new(string.Empty, string.Empty, BrowserOnly: true));

    private void BeginEdit(PlaybackSourceCard? card, CustomPlaybackSource? draft)
    {
        if (IsBusy)
        {
            return;
        }
        _editingCard = card;
        EditName = draft?.Name ?? EditorTitle;
        if (!TrySetEditorIcon(draft?.IconPng ?? card?.IconPng))
        {
            TrySetEditorIcon(null);
        }
        SiteAddress = draft?.UrlTemplate ?? EditableAddress(card?.Source) ?? string.Empty;
        ApiAddress = card?.Source.ApiOrigin ?? string.Empty;
        BrowserOnly = draft?.BrowserOnly ?? card?.Source.IsBrowserOnly == true;
        SourcePreset = draft?.IsPreset ?? card?.Source.IsPreset == true;
        SourceAutoLoad = (draft?.AutoLoadEpisodes ?? card?.Source.AutoLoadEpisodes == true) && CanAutoLoad;
        SourceEnabled = card?.BuiltIn?.ConfiguredEnabled ?? !(draft?.Disabled ?? false);
        EditMessage = null;
        OnPropertyChanged(nameof(EditingCustom));
        OnPropertyChanged(nameof(EditingBuiltIn));
        OnPropertyChanged(nameof(CanChangeBrowserMode));
        OnPropertyChanged(nameof(HasApi));
        OnPropertyChanged(nameof(OriginalUrl));
        OnPropertyChanged(nameof(OriginalApi));
        OnPropertyChanged(nameof(ReferenceIconUrl));
        OnPropertyChanged(nameof(ReferenceSearchUrl));
        OnPropertyChanged(nameof(AddressHint));
        OnPropertyChanged(nameof(EditorTitle));
        IsEditing = true;
    }

    [RelayCommand]
    private void CloseEditor()
    {
        IsEditing = false;
        _editingCard = null;
        TrySetEditorIcon(null);
        EditMessage = null;
    }

    [RelayCommand]
    private Task ChooseIconAsync() => UpdateAsync(async () =>
    {
        var path = dialogs.PickFile(loc.Text("Playback.Card.ChooseIcon"), loc.Text("Playback.Card.IconFiles"));
        if (path is null)
        {
            return;
        }
        var png = await SourceIconImage.ImportAsync(path);
        if (png is null || !TrySetEditorIcon(png))
        {
            EditMessage = loc.Text("Playback.Card.IconInvalid");
            return;
        }
        EditMessage = null;
    });

    [RelayCommand]
    private Task DownloadReferenceIconAsync(CancellationToken ct) => UpdateAsync(async () =>
    {
        if (_editingCard?.BuiltIn is not { } builtIn || ReferenceIconUrl is null)
        {
            return;
        }
        EditMessage = loc.Text("Playback.Card.IconFetching");
        var bytes = await sourceIcons.DownloadAsync(builtIn.Id, ct);
        var png = bytes is null ? null : await SourceIconImage.ImportAsync(bytes);
        EditMessage = png is not null && TrySetEditorIcon(png)
            ? loc.Text("Playback.Card.IconReady")
            : loc.Text("Playback.Card.IconFetchFailed");
    });

    [RelayCommand]
    private void UseReferenceSearch()
    {
        if (ReferenceSearchUrl is { } address)
        {
            SiteAddress = address;
            EditMessage = loc.Text("Playback.Card.ReferenceSearchReady");
        }
    }

    [RelayCommand]
    private void ClearIcon()
    {
        TrySetEditorIcon(null);
        EditMessage = null;
    }

    private bool TrySetEditorIcon(string? png)
    {
        var image = SourceIconImage.Decode(png);
        if (png is not null && image is null)
        {
            return false;
        }
        _editIconPng = png;
        EditIconImage = image ?? SourceIconImage.BundledFor(_editingCard?.BuiltIn?.Id);
        return true;
    }

    [RelayCommand]
    private Task SaveEditorAsync() => UpdateAsync(async () =>
    {
        if (_editingCard?.BuiltIn is { } builtIn)
        {
            var options = new BuiltInPlaybackOptions(
                Override(SiteAddress, EditableAddress(builtIn.Original)),
                Override(ApiAddress, OriginalApi), Disabled: !SourceEnabled,
                IsPreset: SourcePreset, AutoLoadEpisodes: SourceAutoLoad && CanAutoLoad, IconPng: _editIconPng);
            if (!await catalog.SaveBuiltInSourceAsync(builtIn.Id, options))
            {
                EditMessage = loc.Text("Playback.InvalidSourceAddress");
                return;
            }
        }
        else
        {
            var original = _editingCard?.Custom;
            var replacement = new CustomPlaybackSource(EditName.Trim(), SiteAddress.Trim(), BrowserOnly,
                SourcePreset, SourceAutoLoad && CanAutoLoad, original?.Id ?? Guid.NewGuid().ToString("N"), !SourceEnabled, _editIconPng);
            if (!PlaybackCatalog.IsValidSource(replacement))
            {
                EditMessage = AddressHint;
                return;
            }
            if (_editingCard?.AnimeFlowKey is { } key)
            {
                if (!await catalog.SaveAnimeFlowSourceAsync(key, replacement))
                {
                    EditMessage = loc.Text("Playback.Card.SaveFailed");
                    return;
                }
                CloseEditor();
                await ReloadWithMessageAsync();
                return;
            }

            var sources = await catalog.GetCustomSourcesAsync();
            if (original is null && sources.Count >= PlaybackCatalog.MaxCustomSources)
            {
                EditMessage = loc.Text("Playback.SourceLimit");
                return;
            }
            if (original is not null && !sources.Any(source => source.Id == original.Id))
            {
                EditMessage = loc.Text("Playback.Card.SaveFailed");
                return;
            }
            await catalog.SaveCustomSourcesAsync(original is null ? [.. sources, replacement]
                : sources.Select(source => source.Id == original.Id ? replacement : source).ToArray());
        }
        CloseEditor();
        await ReloadWithMessageAsync();
    });

    [RelayCommand]
    private Task ResetEditorAsync() => UpdateAsync(async () =>
    {
        if (_editingCard?.BuiltIn is not { } builtIn || !await catalog.SaveBuiltInSourceAsync(builtIn.Id, new()))
        {
            return;
        }
        CloseEditor();
        await ReloadWithMessageAsync();
    });

    [RelayCommand]
    private Task RemoveCardAsync(SourceCardRow row) => UpdateAsync(async () =>
    {
        if (row.Card.BuiltIn is { } builtIn)
        {
            await catalog.SetBuiltInHiddenAsync(builtIn.Id, true);
        }
        else if (row.Card.Custom is { } custom)
        {
            if (!dialogs.Confirm(loc.Format("Playback.Card.DeleteConfirm", row.Name)))
            {
                return;
            }
            if (row.Card.AnimeFlowKey is { } key)
            {
                await catalog.RemoveAnimeFlowSourceAsync(key);
            }
            else
            {
                var sources = await catalog.GetCustomSourcesAsync();
                await catalog.SaveCustomSourcesAsync(sources.Where(item => item.Id != custom.Id).ToArray());
            }
        }
        await ReloadWithMessageAsync();
    });

    [RelayCommand]
    private Task RestoreCardAsync(SourceCardRow row) => UpdateAsync(async () =>
    {
        if (row.Card.BuiltIn is { } builtIn)
        {
            await catalog.SetBuiltInHiddenAsync(builtIn.Id, false);
            await ReloadWithMessageAsync();
        }
    });

    internal Task MoveAdjacentAsync(string id, int direction)
    {
        var index = VisibleCards.ToList().FindIndex(row => row.Card.Id == id);
        var target = index + direction;
        return index >= 0 && target >= 0 && target < VisibleCards.Count
            ? MoveAsync(id, VisibleCards[target].Card.Id, after: direction > 0) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task ToggleDefaultSourceAsync(SourceCardRow row) => UpdateAsync(async () =>
    {
        if (!await catalog.SetDefaultSourceAsync(row.IsDefault ? null : row.Card.Id))
        {
            return;
        }
        await ReloadWithMessageAsync();
    });

    public Task MoveAsync(string id, string targetId, bool after) => UpdateAsync(async () =>
    {
        if (id == targetId || !VisibleCards.Any(item => item.Card.Id == id) || !VisibleCards.Any(item => item.Card.Id == targetId))
        {
            return;
        }
        var ids = _cards.Select(card => card.Id).ToList();
        ids.Remove(id);
        ids.Insert(ids.IndexOf(targetId) + (after ? 1 : 0), id);
        await catalog.SaveSourceOrderAsync(ids);
        await ReloadWithMessageAsync();
    });

    [RelayCommand]
    private void DuplicateCard(SourceCardRow row)
    {
        var source = TransferSource(row);
        if (source is null)
        {
            Message = loc.Text("Playback.Card.InvalidTransfer");
            return;
        }
        var name = loc.Format("Playback.Card.CopyName", row.Name);
        var starts = StringInfo.ParseCombiningCharacters(name);
        var end = starts.FirstOrDefault(index => index >= 76, name.Length);
        BeginEdit(null, source with { Name = name.Length <= 80 ? name : name[..end], IconPng = row.Card.IconPng });
    }

    public string? CopyCard(SourceCardRow row)
    {
        if (TransferSource(row) is not { } source || !PlaybackSourceTransfer.IsShareable(source))
        {
            Message = loc.Text("Playback.Card.InvalidTransfer");
            return null;
        }
        return PlaybackSourceTransfer.Serialize(source);
    }

    public void CopyCompleted() => Message = loc.Text("Playback.Card.Copied");

    public void ClipboardUnavailable() => Message = loc.Text("Playback.Card.ClipboardUnavailable");

    public void PasteCard(string text)
    {
        if (PlaybackSourceTransfer.Deserialize(text) is not { } source)
        {
            Message = loc.Text("Playback.Card.InvalidTransfer");
            return;
        }
        if (_cards.Any(card => card.Custom?.UrlTemplate == source.UrlTemplate || card.Source.BrowserAddressTemplate == source.UrlTemplate))
        {
            Message = loc.Text("Playback.Card.DuplicateAddress");
            return;
        }
        BeginEdit(null, source);
    }

    private static CustomPlaybackSource? TransferSource(SourceCardRow row)
        => row.Card.Custom is { } custom ? new(custom.Name, custom.UrlTemplate, custom.BrowserOnly)
            : row.Card.Source.BrowserAddressTemplate is { } template ? new(row.Name, template, BrowserOnly: true) : null;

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
            SubscriptionSources = sources.Where(source => !_cards.Any(card => card.Custom?.UrlTemplate == source.UrlTemplate)).ToArray();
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
    private void AddSubscriptionSource()
    {
        if (SelectedSubscriptionSource is { } source)
        {
            BeginEdit(null, source);
        }
    }

    [RelayCommand]
    private async Task SaveYouTubeKeyAsync(string? key)
    {
        if (key is null || !PlaybackCatalog.IsValidYouTubeKey(key.Trim()))
        {
            Message = loc.Text("Playback.EnterKey");
            return;
        }
        await catalog.SaveYouTubeKeyAsync(key.Trim());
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

    private async Task UpdateAsync(Func<Task> update)
    {
        if (IsBusy)
        {
            return;
        }
        IsBusy = true;
        try
        {
            await update();
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteException)
        {
            logger.LogWarning(ex, "Failed to update playback source settings.");
            if (IsEditing)
            {
                EditMessage = loc.Text("Playback.Card.SaveFailed");
            }
            else
            {
                Message = loc.Text("Playback.Card.SaveFailed");
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ReloadWithMessageAsync()
    {
        await LoadAsync();
        Message = loc.Text("Playback.SourcesSaved");
    }

    private static string? EditableAddress(PlaybackSource? source) => source?.Provider == PlaybackProvider.None
        ? source.BrowserAddressTemplate : source?.WebsiteOrigin?.AbsoluteUri;

    private static string? Override(string value, string? original)
        => string.IsNullOrWhiteSpace(value) || value.Trim() == original ? null : value.Trim();
}
