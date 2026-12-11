using System.IO;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AniVault.ViewModels;

public sealed partial class SettingsCacheRow(LibraryCacheKind kind, string name, long bytes, string size, string share,
    bool selected, Action selectionChanged) : ObservableObject
{
    public LibraryCacheKind Kind { get; } = kind;
    public string Name { get; } = name;
    public long Bytes { get; } = bytes;
    public string Size { get; } = size;
    public string Share { get; } = share;
    public bool HasBytes => Bytes > 0;
    [ObservableProperty] private bool _isSelected = selected;

    partial void OnIsSelectedChanged(bool value) => selectionChanged();
}

public sealed record CacheRingSlice(LibraryCacheKind Kind, double Share, bool Selected);

public sealed partial class SettingsCacheViewModel(ILibraryCacheService cache, IDialogService dialogs, ILocalizationService loc,
    IAppPathService paths) : ViewModelBase
{
    [ObservableProperty] private IReadOnlyList<SettingsCacheRow> _rows = [];
    [ObservableProperty] private IReadOnlyList<CacheRingSlice> _slices = [];
    [ObservableProperty] private string? _totalSize;
    [ObservableProperty] private string? _selectedSize;
    [ObservableProperty] private string? _status;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleSelectionCommand))]
    private bool _isBusy;

    private long SelectedBytes => Rows.Where(row => row.IsSelected).Sum(row => row.Bytes);
    private bool AllSelected => Rows.Where(row => row.HasBytes).All(row => row.IsSelected);
    public string ToggleLabel => loc.Text(AllSelected ? "Settings.Cache.DeselectAll" : "Settings.Cache.SelectAll");
    public string ClearLabel => loc.Format("Settings.Cache.ClearSelected", SelectedSize ?? string.Empty);
    public string? CacheFolder => paths.IsConfigured ? paths.DisposableCacheDirectory : null;

    private bool CanRefresh() => !IsBusy;
    private bool CanClearSelected() => !IsBusy && SelectedBytes > 0;
    private bool CanToggleSelection() => !IsBusy && Rows.Any(row => row.HasBytes);

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => RunAsync(MeasureAsync);

    [RelayCommand(CanExecute = nameof(CanToggleSelection))]
    private void ToggleSelection()
    {
        var shouldSelect = !AllSelected;
        foreach (var row in Rows.Where(row => row.HasBytes))
        {
            row.IsSelected = shouldSelect;
        }
    }

    [RelayCommand(CanExecute = nameof(CanClearSelected))]
    private async Task ClearSelectedAsync()
    {
        if (!CanClearSelected() || !dialogs.Confirm(loc.Format("Settings.Cache.Confirm", SelectedSize), loc.Text("Settings.Cache.Title")))
        {
            return;
        }

        var kinds = Rows.Where(row => row.IsSelected && row.HasBytes).Select(row => row.Kind).ToArray();
        await RunAsync(async () =>
        {
            var result = await cache.ClearAsync(kinds);
            await MeasureAsync();
            Status = result.SkippedFiles == 0
                ? loc.Format("Settings.Cache.Cleared", FormatSize(result.RemovedBytes))
                : loc.Format("Settings.Cache.Partial", FormatSize(result.RemovedBytes), result.SkippedFiles);
        });
    }

    private async Task RunAsync(Func<Task> operation)
    {
        IsBusy = true;
        Status = null;
        try
        {
            await operation();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = loc.Text("Settings.Cache.Unavailable");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task MeasureAsync()
    {
        var data = await cache.MeasureAsync();
        var total = data.Sum(item => item.Bytes);
        var previous = Rows.ToDictionary(row => row.Kind);
        Rows = data.Select(item => new SettingsCacheRow(item.Kind, loc.Text($"Settings.Cache.{item.Kind}"),
            item.Bytes, FormatSize(item.Bytes), FormatShare(item.Bytes, total), item.Bytes > 0
                && (previous.GetValueOrDefault(item.Kind) is not { HasBytes: true } old || old.IsSelected), RefreshSelection)).ToArray();
        TotalSize = FormatSize(total);
        RefreshSelection();
    }

    private void RefreshSelection()
    {
        var total = Rows.Sum(row => row.Bytes);
        Slices = Rows.Where(row => row.HasBytes)
            .Select(row => new CacheRingSlice(row.Kind, (double)row.Bytes / total, row.IsSelected)).ToArray();
        SelectedSize = FormatSize(SelectedBytes);
        OnPropertyChanged(nameof(ToggleLabel));
        OnPropertyChanged(nameof(ClearLabel));
        ToggleSelectionCommand.NotifyCanExecuteChanged();
        ClearSelectedCommand.NotifyCanExecuteChanged();
    }

    private static string FormatShare(long bytes, long total)
        => bytes == 0 || total == 0 ? "0%" : (double)bytes / total < 0.01 ? "<1%" : $"{(double)bytes / total:0%}";

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1024L * 1024 * 1024 => $"{bytes / (1024d * 1024 * 1024):0.##} GiB",
        >= 1024 * 1024 => $"{bytes / (1024d * 1024):0.##} MiB",
        >= 1024 => $"{bytes / 1024d:0.##} KiB",
        _ => $"{bytes} B",
    };
}
