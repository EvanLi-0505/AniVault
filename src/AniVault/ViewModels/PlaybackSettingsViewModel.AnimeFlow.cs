using System.IO;
using AniVault.Metadata;
using AniVault.Playback;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AniVault.ViewModels;

public sealed partial class AnimeFlowPreviewRow(AnimeFlowPreviewItem preview, ILocalizationService loc, Action selectionChanged)
    : ObservableObject
{
    private AnimeFlowEntryStatus _status = preview.Status;
    [ObservableProperty] private bool _isSelected;

    public AnimeFlowDirectoryEntry Entry => preview.Entry;
    public bool CanSelect => _status == AnimeFlowEntryStatus.Available;
    public string StatusLabel => loc.Text($"Playback.AnimeFlow.{_status}");

    partial void OnIsSelectedChanged(bool value) => selectionChanged();

    internal void MarkExisting()
    {
        IsSelected = false;
        _status = AnimeFlowEntryStatus.Existing;
        OnPropertyChanged(nameof(CanSelect));
        OnPropertyChanged(nameof(StatusLabel));
    }

    internal void RefreshLabels() => OnPropertyChanged(nameof(StatusLabel));
}

public sealed partial class PlaybackSettingsViewModel
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportAnimeFlowCommand))]
    private IReadOnlyList<AnimeFlowPreviewRow> _animeFlowRows = [];
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ImportAnimeFlowCommand))]
    private bool _isReadingAnimeFlow;
    [ObservableProperty] private string? _animeFlowMessage;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ReadAnimeFlowAsync(CancellationToken ct)
    {
        IsReadingAnimeFlow = true;
        AnimeFlowRows = [];
        AnimeFlowMessage = loc.Text("Playback.AnimeFlow.Loading");
        try
        {
            var preview = await catalog.PreviewAnimeFlowAsync(ct);
            AnimeFlowRows = preview.Entries.Select(item =>
                new AnimeFlowPreviewRow(item, loc, ImportAnimeFlowCommand.NotifyCanExecuteChanged)).ToArray();
            AnimeFlowMessage = !preview.Enabled ? loc.Text("Playback.AnimeFlow.OnlineDisabled")
                : preview.Entries.Count == 0 ? loc.Text("Playback.AnimeFlow.Empty")
                : preview.Partial ? loc.Text("Playback.AnimeFlow.Partial")
                : loc.Format("Playback.AnimeFlow.Count", preview.Entries.Count);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            AnimeFlowMessage = loc.Text("Playback.AnimeFlow.Canceled");
        }
        catch (Exception ex) when (ex is MetadataProviderException or IOException or OperationCanceledException)
        {
            AnimeFlowMessage = loc.Text("Playback.AnimeFlow.Failed");
        }
        finally
        {
            IsReadingAnimeFlow = false;
        }
    }

    private bool CanImportAnimeFlow() => !IsReadingAnimeFlow && AnimeFlowRows.Any(row => row.CanSelect && row.IsSelected);

    [RelayCommand(CanExecute = nameof(CanImportAnimeFlow))]
    private Task ImportAnimeFlowAsync() => UpdateAsync(async () =>
    {
        var selected = AnimeFlowRows.Where(row => row.CanSelect && row.IsSelected).ToArray();
        if (selected.Length == 0)
        {
            return;
        }

        var added = await catalog.ImportAnimeFlowAsync(selected.Select(row => row.Entry).ToArray());
        await LoadAsync();
        foreach (var row in selected)
        {
            if (_cards.Any(card => string.Equals(card.AnimeFlowKey, row.Entry.Key, StringComparison.OrdinalIgnoreCase)))
            {
                row.MarkExisting();
            }
            else
            {
                row.IsSelected = false;
            }
        }
        AnimeFlowMessage = loc.Format("Playback.AnimeFlow.Imported", added, selected.Length - added);
    });
}
