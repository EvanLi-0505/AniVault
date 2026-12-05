using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace AniVault.Controls;

/// <summary>A titled, horizontally-scrolling strip of <see cref="MediaCard"/>s. Used on the Home page.</summary>
public partial class MediaRow : UserControl
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(string), typeof(MediaRow), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable), typeof(MediaRow), new PropertyMetadata(null));

    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(
        nameof(OpenCommand), typeof(ICommand), typeof(MediaRow), new PropertyMetadata(null));

    private static readonly DependencyProperty GlideOffsetProperty = DependencyProperty.Register(
        "GlideOffset", typeof(double), typeof(MediaRow), new PropertyMetadata(0d, (sender, args) =>
        {
            var row = (MediaRow)sender;
            row.RowScroller.ScrollToHorizontalOffset((double)args.NewValue);
        }));

    private readonly PosterDragMotion _motion = new();
    private Point? _press;
    private double _startOffset;
    private double _dragOffset;
    private DoubleAnimation? _glide;

    public MediaRow()
    {
        InitializeComponent();
        Unloaded += (_, _) =>
        {
            _press = null;
            if (RowScroller.IsMouseCaptured)
            {
                RowScroller.ReleaseMouseCapture();
            }
            StopGlide();
        };
    }

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public ICommand? OpenCommand
    {
        get => (ICommand?)GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    private void OnPosterPress(object sender, MouseButtonEventArgs e)
    {
        _startOffset = StopGlide();
        _press = null;
        if (RowScroller.ScrollableWidth > 0)
        {
            _press = e.GetPosition(RowScroller);
            _motion.Start(_press.Value.X, e.Timestamp);
        }
    }

    private void OnPosterMove(object sender, MouseEventArgs e)
    {
        if (_press is not { } anchor || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var point = e.GetPosition(RowScroller);
        _motion.Record(point.X, e.Timestamp);
        var delta = point - anchor;
        // The poster button owns the press until horizontal movement becomes a drag.
        if (!RowScroller.IsMouseCaptured &&
            (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance ||
             Math.Abs(delta.X) < Math.Abs(delta.Y) || !RowScroller.CaptureMouse()))
        {
            return;
        }

        _dragOffset = Math.Clamp(_startOffset - delta.X, 0, RowScroller.ScrollableWidth);
        RowScroller.ScrollToHorizontalOffset(_dragOffset);
        e.Handled = true;
    }

    private void OnPosterRelease(object sender, MouseButtonEventArgs e)
    {
        var anchor = _press;
        _press = null;
        if (anchor is { } start && RowScroller.IsMouseCaptured)
        {
            e.Handled = true;
            var x = e.GetPosition(RowScroller).X;
            _dragOffset = Math.Clamp(_startOffset - (x - start.X), 0, RowScroller.ScrollableWidth);
            RowScroller.ScrollToHorizontalOffset(_dragOffset);
            RowScroller.ReleaseMouseCapture();
            var speed = -_motion.ReleaseVelocity(x, e.Timestamp);
            var destination = Math.Clamp(_dragOffset + PosterDragMotion.Travel(speed), 0, RowScroller.ScrollableWidth);
            if (SystemParameters.ClientAreaAnimation && Math.Abs(destination - _dragOffset) >= 1)
            {
                StartGlide(destination, speed);
            }
        }
    }

    private void StartGlide(double destination, double speed)
    {
        var animation = new DoubleAnimation(_dragOffset, destination,
            PosterDragMotion.GlideDuration(destination - _dragOffset, speed))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        _glide = animation;
        animation.Completed += (_, _) =>
        {
            if (ReferenceEquals(_glide, animation))
            {
                StopGlide();
            }
        };
        BeginAnimation(GlideOffsetProperty, animation);
    }

    private double StopGlide()
    {
        if (_glide is null)
        {
            return RowScroller.HorizontalOffset;
        }

        var current = (double)GetValue(GlideOffsetProperty);
        _glide = null;
        BeginAnimation(GlideOffsetProperty, null);
        SetValue(GlideOffsetProperty, current);
        return current;
    }

    private void OnRowLostMouseCapture(object sender, MouseEventArgs e)
    {
        // Capturing the row also raises this event from the poster button that lost capture.
        if (!RowScroller.IsMouseCaptured)
        {
            _press = null;
        }
    }

    /// <summary>
    /// Hands every wheel tick straight to whatever ScrollViewer contains this row, instead of
    /// letting the row's own (horizontal-only) ScrollViewer swallow it. Without this, scrolling
    /// the page feels like it randomly stops working depending on whether the mouse happens to
    /// be over one of the horizontally-scrolling rows. Re-raising on the *parent* (not on
    /// <c>RowScroller</c> itself) means the synthetic bubble never re-enters this same
    /// ScrollViewer — it only travels further up, to the page's real vertical scroller.
    /// </summary>
    private void OnRowPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not FrameworkElement { Parent: UIElement parent })
        {
            return;
        }

        e.Handled = true;
        parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = MouseWheelEvent,
        });
    }
}
