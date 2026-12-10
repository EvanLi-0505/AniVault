using System.Runtime.CompilerServices;
using AniVault.Playback;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace AniVault.ViewModels;

public sealed partial class SettingsDanmakuViewModel(IDanmakuSettingsService settings, ILocalizationService loc,
    ILogger<SettingsDanmakuViewModel> logger) : ViewModelBase
{
    [ObservableProperty] private bool _isReady;
    [ObservableProperty] private string? _status;

    public DanmakuDisplayOptions Options => settings.Current;
    public bool ShowScrolling { get => Options.ShowScrolling; set => Change(Options with { ShowScrolling = value }); }
    public bool ShowTop { get => Options.ShowTop; set => Change(Options with { ShowTop = value }); }
    public bool ShowBottom { get => Options.ShowBottom; set => Change(Options with { ShowBottom = value }); }
    public int FontSize { get => Options.FontSize; set => Change(Options with { FontSize = value }); }
    public int Opacity { get => Options.Opacity; set => Change(Options with { Opacity = value }); }
    public int ScrollSpeed { get => Options.ScrollSpeed; set => Change(Options with { ScrollSpeed = value }); }
    public int DisplayArea { get => Options.DisplayArea; set => Change(Options with { DisplayArea = value }); }

    public override async Task LoadAsync()
    {
        try
        {
            await settings.LoadAsync();
            Status = null;
            OnPropertyChanged(string.Empty);
            IsReady = true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not load the danmaku display settings.");
            Status = loc.Text("Settings.Danmaku.LoadFailed");
        }
    }

    private void Change(DanmakuDisplayOptions next, [CallerMemberName] string? property = null)
    {
        if (!IsReady || next == Options)
        {
            return;
        }
        Status = null;
        var save = settings.SaveAsync(next);
        OnPropertyChanged(property);
        OnPropertyChanged(nameof(Options));
        _ = ReportSaveFailureAsync(save);
    }

    private async Task ReportSaveFailureAsync(Task save)
    {
        try { await save; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not save the danmaku display settings.");
            Status = loc.Text("Settings.Danmaku.SaveFailed");
        }
    }
}
