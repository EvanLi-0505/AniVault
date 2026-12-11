using System.Globalization;
using System.Windows;
using System.Windows.Media;

using AniVault.Playback;

namespace AniVault.Controls;

public sealed class DanmakuOverlay : FrameworkElement
{
    private sealed record Label(Drawing Drawing, double Width);

    private readonly Dictionary<int, Label> _labels = [];
    private DanmakuTrack? _track;
    private DanmakuDensity _density;
    private long _time;
    private const int MaxVisible = 160;

    public static readonly DependencyProperty OptionsProperty = DependencyProperty.Register(
        nameof(Options), typeof(DanmakuDisplayOptions), typeof(DanmakuOverlay),
        new FrameworkPropertyMetadata(new DanmakuDisplayOptions(), FrameworkPropertyMetadataOptions.AffectsRender,
            (owner, args) =>
            {
                if (((DanmakuDisplayOptions)args.OldValue).FontSize != ((DanmakuDisplayOptions)args.NewValue).FontSize)
                {
                    ((DanmakuOverlay)owner)._labels.Clear();
                }
            }));

    public DanmakuDisplayOptions Options
    {
        get => (DanmakuDisplayOptions)GetValue(OptionsProperty);
        set => SetValue(OptionsProperty, value);
    }

    public static readonly DependencyProperty PaddingProperty = DependencyProperty.Register(
        nameof(Padding), typeof(Thickness), typeof(DanmakuOverlay),
        new FrameworkPropertyMetadata(new Thickness(0, 82, 0, 85), FrameworkPropertyMetadataOptions.AffectsRender));

    public Thickness Padding
    {
        get => (Thickness)GetValue(PaddingProperty);
        set => SetValue(PaddingProperty, value);
    }

    internal void ShowFrame(DanmakuTrack? track, DanmakuDensity density, long time)
    {
        if (ReferenceEquals(track, _track) && density == _density && time == _time)
        {
            return;
        }
        if (!ReferenceEquals(track, _track))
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
        var options = Options;
        var top = Padding.Top;
        var bottom = ActualHeight - Padding.Bottom;
        var height = bottom - top;
        var rowHeight = options.FontSize + 6;
        if (_track is null || options.Opacity == 0 || ActualWidth < 100 || height < rowHeight)
        {
            return;
        }

        var first = -1;
        var drawn = 0;
        var lanes = Math.Max(1, (int)(height * options.DisplayArea / 100 / rowHeight));
        var outline = (Pen)FindResource("Pen.DanmakuOutline");
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        dc.PushOpacity(options.Opacity / 100d);
        foreach (var (index, comment) in _track.At(_time, _density, options))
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
                var text = new FormattedText(comment.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), options.FontSize, foreground, dpi)
                {
                    MaxTextWidth = Math.Max(100, ActualWidth * 0.8),
                    MaxLineCount = 1,
                    Trimming = TextTrimming.CharacterEllipsis,
                };
                var glyphs = text.BuildGeometry(new Point());
                var drawing = new DrawingGroup();
                using (var context = drawing.Open())
                {
                    context.DrawGeometry(null, outline, glyphs);
                    context.DrawGeometry(foreground, null, glyphs);
                }
                drawing.Freeze();
                label = new Label(drawing, text.Width);
                _labels[index] = label;
            }
            var age = _time - comment.Time;
            var lane = index % lanes;
            var x = comment.Mode == 1
                ? ActualWidth - (ActualWidth + label.Width) * age / options.ScrollDuration
                : (ActualWidth - label.Width) / 2;
            var y = comment.Mode == 4 ? bottom - (lane + 1) * rowHeight : top + lane * rowHeight;
            dc.PushTransform(new TranslateTransform(x, y));
            dc.DrawDrawing(label.Drawing);
            dc.Pop();
        }
        dc.Pop();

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

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        _labels.Clear();
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }
}
