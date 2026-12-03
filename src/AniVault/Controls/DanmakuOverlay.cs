using System.Globalization;
using System.Windows;
using System.Windows.Media;

using AniVault.Playback;

namespace AniVault.Controls;

public sealed class DanmakuOverlay : FrameworkElement
{
    private readonly Dictionary<int, FormattedText> _labels = [];
    private DanmakuTrack? _track;
    private DanmakuDensity _density;
    private long _time;
    private const int MaxVisible = 160;

    internal void ShowFrame(DanmakuTrack? track, DanmakuDensity density, long time)
    {
        if (ReferenceEquals(track, _track) && density == _density && time == _time)
        {
            return;
        }
        if (!ReferenceEquals(track, _track) || Math.Abs(time - _time) > DanmakuTrack.Duration)
        {
            _labels.Clear();
        }
        _track = track;
        _density = density;
        _time = time;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (_track is null || ActualWidth < 100 || ActualHeight < 100)
        {
            return;
        }

        var first = -1;
        var drawn = 0;
        const double top = 82;
        const double bottom = 85;
        var lanes = Math.Max(1, (int)((ActualHeight - top - bottom) * 0.55 / 26));
        var scrim = (Brush)FindResource("Brush.Scrim");
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var (index, comment) in _track.At(_time, _density))
        {
            if (drawn++ == MaxVisible)
            {
                break;
            }
            if (first < 0)
            {
                first = index;
            }
            if (!_labels.TryGetValue(index, out var label))
            {
                var color = Color.FromRgb((byte)(comment.Color >> 16), (byte)(comment.Color >> 8), (byte)comment.Color);
                var foreground = new SolidColorBrush(color);
                foreground.Freeze();
                label = new FormattedText(comment.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 20, foreground, dpi)
                {
                    MaxTextWidth = Math.Max(100, ActualWidth * 0.8),
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis,
                };
                _labels[index] = label;
            }
            var age = _time - comment.Time;
            if (comment.Mode != 1 && age >= 4000)
            {
                continue;
            }
            var lane = index % lanes;
            var x = comment.Mode == 1
                ? ActualWidth - (ActualWidth + label.Width) * age / DanmakuTrack.Duration
                : (ActualWidth - label.Width) / 2;
            var y = comment.Mode == 4 ? Math.Max(0, ActualHeight - bottom - lane * 26) : top + lane * 26;
            var backdrop = new Rect(x - 2, y, label.Width + 4, label.Height);
            dc.DrawRoundedRectangle(scrim, null, backdrop, 3, 3);
            dc.DrawText(label, new Point(x, y));
        }

        if (_labels.Count > MaxVisible * 2)
        {
            foreach (var index in _labels.Keys.Where(index => first < 0 || index < first || index >= first + MaxVisible * 8).ToArray())
            {
                _labels.Remove(index);
            }
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        _labels.Clear();
        base.OnRenderSizeChanged(sizeInfo);
    }
}
