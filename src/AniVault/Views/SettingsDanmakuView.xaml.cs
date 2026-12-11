using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AniVault.Playback;
using AniVault.Services;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class SettingsDanmakuView : UserControl
{
    private readonly DispatcherTimer _previewTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _previewClock = new();
    private DanmakuTrack? _sample;

    public SettingsDanmakuView()
    {
        InitializeComponent();
        _previewTimer.Tick += (_, _) => DrawFrame();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (LocalizationService.Instance is { } loc)
        {
            _sample = DanmakuTrack.Preview(loc.Text("Settings.Danmaku.SampleScrolling"),
                loc.Text("Settings.Danmaku.Top"), loc.Text("Settings.Danmaku.Bottom"));
        }
        UpdatePreview();
        if (DataContext is SettingsDanmakuViewModel vm)
        {
            await vm.LoadAsync();
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _previewTimer.Stop();
        _previewClock.Reset();
        DanDanSecret.Clear();
    }

    private async void OnSaveDanDan(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsDanmakuViewModel vm)
        {
            var secret = DanDanSecret.Password;
            DanDanSecret.Clear();
            await vm.SaveDanDanAsync(secret);
        }
    }

    private async void OnClearDanDan(object sender, RoutedEventArgs e)
    {
        if (DataContext is SettingsDanmakuViewModel vm)
        {
            DanDanSecret.Clear();
            await vm.SaveDanDanAsync("", remove: true);
        }
    }

    private void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdatePreview();

    private void UpdatePreview()
    {
        if (IsLoaded && IsVisible && _sample is not null)
        {
            _previewClock.Start();
            _previewTimer.Start();
            DrawFrame();
        }
        else
        {
            _previewTimer.Stop();
            _previewClock.Stop();
        }
    }

    private void DrawFrame() => Preview.ShowFrame(_sample, DanmakuDensity.All,
        _previewClock.ElapsedMilliseconds % DanmakuTrack.PreviewDuration);
}
