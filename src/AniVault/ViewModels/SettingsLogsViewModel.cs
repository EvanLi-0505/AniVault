using System.IO;
using AniVault.Services;
using AniVault.Services.Logging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace AniVault.ViewModels;

public sealed partial class SettingsLogsViewModel(ILocalLogReader reader, ILocalizationService loc, IDialogService dialogs) : ViewModelBase
{
    private IReadOnlyList<LocalLogEntry> _entries = [];
    private IReadOnlyList<LocalLogEntry> _matches = [];
    private bool _readFailed;

    [ObservableProperty] private LogLevel _level = LogLevel.None;
    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private string _preview = string.Empty;
    [ObservableProperty] private string _summary = string.Empty;
    [ObservableProperty] private string? _exportMessage;

    public bool HasLoaded { get; private set; }

    public override Task LoadAsync()
        => HasLoaded ? Task.CompletedTask : RefreshCommand.ExecutionTask ?? RefreshCommand.ExecuteAsync(null);

    [RelayCommand]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        ExportMessage = null;
        ExportSummaryCommand.NotifyCanExecuteChanged();
        Summary = loc.Text("Settings.Logs.Loading");
        try
        {
            _entries = await reader.ReadRecentAsync();
            _readFailed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _readFailed = true;
            _entries = [];
        }
        finally
        {
            HasLoaded = true;
            IsBusy = false;
            UpdatePreview();
        }
    }

    partial void OnLevelChanged(LogLevel value) => UpdatePreview();

    partial void OnKeywordChanged(string value) => UpdatePreview();

    private bool CanExportSummary() => !IsBusy && _matches.Count > 0;

    [RelayCommand(CanExecute = nameof(CanExportSummary))]
    private async Task ExportSummaryAsync()
    {
        var entries = _matches;
        if (!CanExportSummary())
        {
            return;
        }
        var path = dialogs.PickSaveFile(loc.Text("Settings.Logs.Export"), loc.Text("Settings.Logs.TextFileFilter"), "AniVault-Diagnostics.txt");
        if (path is null)
        {
            return;
        }
        try
        {
            await RedactedLogExport.WriteAsync(path, entries, loc.Text("Settings.Logs.ExportHeading"));
            ExportMessage = loc.Text("Settings.Logs.ExportSaved");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ExportMessage = loc.Text("Settings.Logs.ExportFailed");
        }
    }

    internal void UpdatePreview()
    {
        if (IsBusy)
        {
            Summary = loc.Text("Settings.Logs.Loading");
            return;
        }
        if (!HasLoaded)
        {
            return;
        }
        var keyword = Keyword.Trim();
        var matches = _entries.Where(entry => (Level == LogLevel.None || entry.Level == Level)
            && entry.Text.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToArray();
        _matches = matches;
        Preview = string.Join(Environment.NewLine + Environment.NewLine, matches.Select(entry => entry.Text));
        Summary = _readFailed ? loc.Text("Settings.Logs.ReadFailed")
            : _entries.Count == 0 ? loc.Text("Settings.Logs.Empty")
            : matches.Length == 0 ? loc.Text("Settings.Logs.NoMatches")
            : loc.Format("Settings.Logs.Results", matches.Length, _entries.Count);
        ExportSummaryCommand.NotifyCanExecuteChanged();
    }
}
