using System.Runtime.CompilerServices;
using AniVault.Metadata;
using AniVault.Playback;
using AniVault.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;

namespace AniVault.ViewModels;

public sealed partial class SettingsDanmakuViewModel(IDanmakuSettingsService settings, ILocalizationService loc,
    ILogger<SettingsDanmakuViewModel> logger, ISecureSettingsService secrets) : ViewModelBase
{
    [ObservableProperty] private bool _isReady;
    [ObservableProperty] private string? _status;
    [ObservableProperty] private string _danDanAppId = "";
    [ObservableProperty] private string? _danDanStatus;

    public DanmakuDisplayOptions Options => settings.Current;
    public bool ShowScrolling { get => Options.ShowScrolling; set => Change(Options with { ShowScrolling = value }); }
    public bool ShowTop { get => Options.ShowTop; set => Change(Options with { ShowTop = value }); }
    public bool ShowBottom { get => Options.ShowBottom; set => Change(Options with { ShowBottom = value }); }
    public int FontSize { get => Options.FontSize; set => Change(Options with { FontSize = value }); }
    public int Opacity { get => Options.Opacity; set => Change(Options with { Opacity = value }); }
    public int ScrollSpeed { get => Options.ScrollSpeed; set => Change(Options with { ScrollSpeed = value }); }
    public int DisplayArea { get => Options.DisplayArea; set => Change(Options with { DisplayArea = value }); }
    public bool AutoLoad { get => Options.AutoLoad; set => Change(Options with { AutoLoad = value }); }
    public bool IncludeRelated { get => Options.IncludeRelated; set => Change(Options with { IncludeRelated = value }); }

    public override async Task LoadAsync()
    {
        try
        {
            await settings.LoadAsync();
            var credentials = await DanDanCredentials.ReadAsync(secrets);
            DanDanAppId = credentials?.AppId ?? "";
            DanDanStatus = loc.Text(credentials is null ? "Settings.Danmaku.DanDanUnset" : "Settings.Danmaku.DanDanConfigured");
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

    public async Task SaveDanDanAsync(string secret, bool remove = false)
    {
        var id = DanDanAppId.Trim();
        secret = secret.Trim();
        if (!remove && (id.Length is < 1 or > 128 || id.Any(ch => !(char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.'))
            || secret.Length is < 1 or > 512 || secret.Any(char.IsControl)))
        {
            DanDanStatus = loc.Text("Settings.Danmaku.DanDanInvalid");
            return;
        }
        try
        {
            await DanDanCredentials.SaveAsync(secrets, remove ? null : new(id, secret));
            DanDanAppId = remove ? "" : id;
            DanDanStatus = loc.Text(remove ? "Settings.Danmaku.DanDanUnset" : "Settings.Danmaku.DanDanConfigured");
        }
        catch (Exception ex)
        {
            logger.LogError("Could not save the DanDanPlay credentials ({Failure}).", ex.GetType().Name);
            DanDanStatus = loc.Text("Settings.Danmaku.SaveFailed");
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
