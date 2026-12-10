using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using AniVault.Services;
using AniVault.ViewModels;

namespace AniVault.Controls;

public sealed class CacheUsageRing : FrameworkElement
{
    public static readonly DependencyProperty SlicesProperty = DependencyProperty.Register(nameof(Slices),
        typeof(IReadOnlyList<CacheRingSlice>), typeof(CacheUsageRing),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnSlicesChanged));

    public static readonly DependencyProperty TrackProperty = BrushProperty(nameof(Track));
    public static readonly DependencyProperty ThumbnailsProperty = BrushProperty(nameof(Thumbnails));
    public static readonly DependencyProperty ScheduleProperty = BrushProperty(nameof(Schedule));
    public static readonly DependencyProperty StalePlaybackProperty = BrushProperty(nameof(StalePlayback));
    private static readonly DependencyProperty SweepProperty = DependencyProperty.Register("Sweep", typeof(double), typeof(CacheUsageRing),
        new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    public IReadOnlyList<CacheRingSlice>? Slices { get => (IReadOnlyList<CacheRingSlice>?)GetValue(SlicesProperty); set => SetValue(SlicesProperty, value); }
    public Brush Track { get => (Brush)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public Brush Thumbnails { get => (Brush)GetValue(ThumbnailsProperty); set => SetValue(ThumbnailsProperty, value); }
    public Brush Schedule { get => (Brush)GetValue(ScheduleProperty); set => SetValue(ScheduleProperty, value); }
    public Brush StalePlayback { get => (Brush)GetValue(StalePlaybackProperty); set => SetValue(StalePlaybackProperty, value); }

    private static DependencyProperty BrushProperty(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(CacheUsageRing),
        new FrameworkPropertyMetadata(Brushes.Transparent, FrameworkPropertyMetadataOptions.AffectsRender));

    private static void OnSlicesChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ring = (CacheUsageRing)d;
        if (ring.IsVisible && SystemParameters.ClientAreaAnimation)
        {
            ring.BeginAnimation(SweepProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(360))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            });
        }
    }

    protected override void OnRender(DrawingContext context)
    {
        const double thickness = 15;
        var radius = (Math.Min(ActualWidth, ActualHeight) - thickness) / 2;
        if (radius <= 0)
        {
            return;
        }

        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        context.DrawEllipse(null, new Pen(Track, thickness), center, radius, radius);
        var angle = -90d;
        var sweep = (double)GetValue(SweepProperty);
        foreach (var slice in Slices ?? [])
        {
            var degrees = 360 * slice.Share;
            var extent = degrees * sweep;
            if (extent <= 0 || !slice.Selected)
            {
                angle += degrees;
                continue;
            }

            var brush = slice.Kind switch
            {
                LibraryCacheKind.Thumbnails => Thumbnails,
                LibraryCacheKind.Schedule => Schedule,
                _ => StalePlayback,
            };
            var pen = new Pen(brush, thickness);
            if (extent >= 360 - 0.001)
            {
                context.DrawEllipse(null, pen, center, radius, radius);
            }
            else
            {
                var arc = new StreamGeometry();
                using (var path = arc.Open())
                {
                    path.BeginFigure(PointAt(angle), isFilled: false, isClosed: false);
                    path.ArcTo(PointAt(angle + extent), new Size(radius, radius), 0, extent > 180,
                        SweepDirection.Clockwise, isStroked: true, isSmoothJoin: true);
                }
                context.DrawGeometry(null, pen, arc);
            }
            angle += degrees;
        }

        Point PointAt(double degrees)
        {
            var radians = degrees * Math.PI / 180;
            return new Point(center.X + Math.Cos(radians) * radius, center.Y + Math.Sin(radians) * radius);
        }
    }
}
