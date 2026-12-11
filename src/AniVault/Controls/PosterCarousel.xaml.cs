using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using AniVault.ViewModels;

namespace AniVault.Controls;

public partial class PosterCarousel : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource), typeof(IEnumerable<MediaCardViewModel>), typeof(PosterCarousel),
        new PropertyMetadata(null, OnItemsSourceChanged));

    public static readonly DependencyProperty OpenCommandProperty = DependencyProperty.Register(
        nameof(OpenCommand), typeof(ICommand), typeof(PosterCarousel));

    private static readonly DependencyProperty PositionProperty = DependencyProperty.Register(
        "Position", typeof(double), typeof(PosterCarousel),
        new PropertyMetadata(0d, (sender, _) => ((PosterCarousel)sender).OnPositionChanged()));

    // The dimensions match CarouselPoster and its rounded clip in the template.
    private const double PosterWidth = 210;
    private const double PosterHeight = 315;
    private const double StackSpacing = 120;
    private const double CompactSpacing = 148;
    private const int StackMinimum = 5;
    private const double StackViewRadius = 3.5;
    private readonly DispatcherTimer _rotation = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly PosterDragMotion _motion = new();
    private readonly List<Button> _posters = [];
    private readonly List<ToggleButton> _dots = [];
    private int _active;
    private DoubleAnimation? _animation;
    private Point? _press;
    private double _pressPosition;
    private bool _dragging;
    private bool _rebuildQueued;
    private double _layoutScale = 1;

    public PosterCarousel()
    {
        InitializeComponent();
        _rotation.Tick += (_, _) =>
        {
            if (_rotation.IsEnabled && _press is null && _animation is null)
            {
                AnimateTo(NearestPosition() + 1, TimeSpan.FromMilliseconds(290));
            }
        };
        Loaded += (_, _) => QueueRebuild();
        Unloaded += (_, _) =>
        {
            ClearPress();
            SnapTo(NearestPosition());
            _rotation.Stop();
        };
        IsVisibleChanged += (_, _) => RestartRotation();
    }

    public IEnumerable<MediaCardViewModel>? ItemsSource
    {
        get => (IEnumerable<MediaCardViewModel>?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public ICommand? OpenCommand
    {
        get => (ICommand?)GetValue(OpenCommandProperty);
        set => SetValue(OpenCommandProperty, value);
    }

    private double Position => (double)GetValue(PositionProperty);
    private bool UseCompactLayout => _posters.Count < StackMinimum;
    private double SlotWidth => (UseCompactLayout ? CompactSpacing : StackSpacing) * _layoutScale;

    private static void OnItemsSourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var carousel = (PosterCarousel)sender;
        if (e.OldValue is INotifyCollectionChanged oldItems)
        {
            CollectionChangedEventManager.RemoveHandler(oldItems, carousel.OnCollectionChanged);
        }
        if (e.NewValue is INotifyCollectionChanged newItems)
        {
            CollectionChangedEventManager.AddHandler(newItems, carousel.OnCollectionChanged);
        }
        carousel.QueueRebuild();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => QueueRebuild();

    private void QueueRebuild()
    {
        if (_rebuildQueued)
        {
            return;
        }
        _rebuildQueued = true;
        _ = Dispatcher.InvokeAsync(() =>
        {
            _rebuildQueued = false;
            if (IsLoaded)
            {
                Rebuild();
            }
        }, DispatcherPriority.Loaded);
    }

    private void Rebuild()
    {
        ClearPress();
        StopAnimation();
        var currentId = (Caption.DataContext as MediaCardViewModel)?.Id;
        var items = ItemsSource?.ToArray() ?? [];
        var active = Math.Max(0, Array.FindIndex(items, card => card.Id == currentId));
        _posters.Clear();
        _dots.Clear();
        PosterStage.Children.Clear();
        Dots.Children.Clear();
        foreach (var card in items)
        {
            var poster = new Button
            {
                DataContext = card,
                ToolTip = card.Title,
                Style = (Style)FindResource("CarouselPoster"),
                RenderTransform = new TransformGroup { Children = [new ScaleTransform(), new TranslateTransform()] },
            };
            AutomationProperties.SetName(poster, card.Title);
            poster.Click += OnPosterClick;
            _posters.Add(poster);
            PosterStage.Children.Add(poster);

            var dot = new ToggleButton
            {
                Style = (Style)FindResource("CarouselDot"),
                ToolTip = card.Title,
            };
            AutomationProperties.SetName(dot, card.Title);
            dot.Click += OnDotClick;
            _dots.Add(dot);
            Dots.Children.Add(dot);
        }
        Navigation.Visibility = _posters.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ResizeStage();
        _active = active;
        SetCurrentValue(PositionProperty, (double)active);
        ApplySelection();
        PositionPosters();
        RestartRotation();
    }

    private void ApplySelection()
    {
        Caption.DataContext = _posters.Count == 0 ? null : _posters[_active].DataContext;
        for (var index = 0; index < _posters.Count; index++)
        {
            var selected = index == _active;
            _posters[index].IsTabStop = selected;
            _posters[index].SetResourceReference(BorderBrushProperty, selected ? "Brush.TextMuted" : "Brush.Border");
            _dots[index].IsChecked = selected;
            _dots[index].IsTabStop = selected;
        }
    }

    private void OnPositionChanged()
    {
        if (_posters.Count == 0)
        {
            return;
        }

        var selected = WrapIndex(NearestPosition());
        if (selected != _active)
        {
            _active = selected;
            ApplySelection();
        }
        PositionPosters();
    }

    private void PositionPosters()
    {
        if (_posters.Count == 0)
        {
            return;
        }

        var centerX = (PosterStage.ActualWidth - PosterWidth) / 2;
        var centerY = (327 * _layoutScale - PosterHeight) / 2;
        var position = Position;
        var viewRadius = Math.Min(StackViewRadius, _posters.Count / 2.0);
        for (var index = 0; index < _posters.Count; index++)
        {
            var relative = RelativePosition(index, position);
            double slot;
            double distance;
            double opacity;
            if (UseCompactLayout)
            {
                slot = index - (_posters.Count - 1) / 2.0;
                distance = Math.Min(Math.Abs(relative), 1);
                opacity = 1;
            }
            else
            {
                slot = relative;
                distance = Math.Abs(slot);
                opacity = Math.Clamp((viewRadius - distance) * 2, 0, 1);
            }
            var poster = _posters[index];
            poster.Visibility = opacity > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (poster.Visibility == Visibility.Collapsed)
            {
                continue;
            }
            var scale = (1 - 0.14 * Math.Min(distance, 3)) * _layoutScale;
            var transform = (TransformGroup)poster.RenderTransform;
            var size = (ScaleTransform)transform.Children[0];
            var translation = (TranslateTransform)transform.Children[1];
            size.ScaleX = size.ScaleY = scale;
            translation.X = slot * SlotWidth;
            Canvas.SetLeft(poster, centerX);
            Canvas.SetTop(poster, centerY);
            Panel.SetZIndex(poster, (int)((StackViewRadius - distance) * 1000));
            poster.Opacity = opacity;
        }
    }

    private int NearestPosition() => (int)Math.Round(Position, MidpointRounding.AwayFromZero);

    private int WrapIndex(int position)
    {
        var count = _posters.Count;
        return count == 0 ? 0 : (position % count + count) % count;
    }

    private double RelativePosition(int index, double position)
    {
        var count = _posters.Count;
        var difference = index - position;
        return difference - count * Math.Floor(difference / count + 0.5);
    }

    private void Select(int index)
    {
        _rotation.Stop();
        StopAnimation();
        var destination = Position + RelativePosition(index, Position);
        AnimateTo((int)Math.Round(destination), TimeSpan.FromMilliseconds(290));
    }

    private void AnimateTo(int destination, TimeSpan duration)
    {
        if (!SystemParameters.ClientAreaAnimation || Position == destination)
        {
            SnapTo(destination);
            return;
        }

        var animation = new DoubleAnimation(Position, destination, duration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };
        _animation = animation;
        animation.Completed += (_, _) =>
        {
            if (ReferenceEquals(_animation, animation))
            {
                SnapTo(destination);
            }
        };
        BeginAnimation(PositionProperty, animation);
    }

    private void StopAnimation()
        => SetPositionWithoutAnimation(Position);

    private void SetPositionWithoutAnimation(double position)
    {
        _animation = null;
        BeginAnimation(PositionProperty, null);
        SetValue(PositionProperty, position);
    }

    private void SnapTo(int destination)
    {
        SetPositionWithoutAnimation(WrapIndex(destination));
        // Auto-rotation keeps its current five-second cadence. Manual gestures restart it.
        if (!_rotation.IsEnabled)
        {
            RestartRotation();
        }
    }

    private void OnPosterPress(object sender, MouseButtonEventArgs e)
    {
        if (_posters.Count > 1)
        {
            _rotation.Stop();
            StopAnimation();
            _press = e.GetPosition(PosterStage);
            _pressPosition = Position;
            _motion.Start(_press.Value.X, e.Timestamp);
        }
    }

    private void OnPosterMove(object sender, MouseEventArgs e)
    {
        if (_press is not { } anchor || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }
        var point = e.GetPosition(PosterStage);
        _motion.Record(point.X, e.Timestamp);
        var delta = point - anchor;
        if (!_dragging)
        {
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance || Math.Abs(delta.X) < Math.Abs(delta.Y)
                || !PosterStage.CaptureMouse())
            {
                return;
            }
            _dragging = true;
        }
        e.Handled = true;
        SetCurrentValue(PositionProperty, _pressPosition - delta.X / SlotWidth);
    }

    private void OnPosterRelease(object sender, MouseButtonEventArgs e)
    {
        if (_press is not { } anchor)
        {
            return;
        }
        if (!_dragging)
        {
            ClearPress();
            AnimateTo(NearestPosition(), TimeSpan.FromMilliseconds(200));
            return;
        }

        e.Handled = true;
        var x = e.GetPosition(PosterStage).X;
        var speed = -_motion.ReleaseVelocity(x, e.Timestamp);
        SetCurrentValue(PositionProperty, _pressPosition - (x - anchor.X) / SlotWidth);
        ClearPress();
        var travel = SystemParameters.ClientAreaAnimation ? PosterDragMotion.Travel(speed) : 0;
        var destination = (int)Math.Round(Position + travel / SlotWidth, MidpointRounding.AwayFromZero);
        AnimateTo(destination, PosterDragMotion.GlideDuration((destination - Position) * SlotWidth, speed));
    }

    private void OnPosterCaptureLost(object sender, MouseEventArgs e)
    {
        if (_press is not null && !PosterStage.IsMouseCaptured && !PosterStage.IsMouseCaptureWithin)
        {
            ClearPress();
            SnapTo(NearestPosition());
        }
    }

    private void OnPosterStageMouseLeave(object sender, MouseEventArgs e)
    {
        if (_press is not null && !PosterStage.IsMouseCaptureWithin)
        {
            ClearPress();
            AnimateTo(NearestPosition(), TimeSpan.FromMilliseconds(200));
        }
    }

    private void ClearPress()
    {
        _press = null;
        _dragging = false;
        if (PosterStage.IsMouseCaptured)
        {
            PosterStage.ReleaseMouseCapture();
        }
    }

    private void OnPosterClick(object sender, RoutedEventArgs e)
    {
        var index = _posters.IndexOf((Button)sender);
        if (index == _active)
        {
            OpenCurrent();
        }
        else if (index >= 0)
        {
            Select(index);
        }
    }

    private void OnReflectionLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Rectangle { TemplatedParent: Button poster, Fill: VisualBrush brush } reflection
            && poster.Template.FindName("PosterArtwork", poster) is Image artwork
            && !ReferenceEquals(brush.Visual, artwork))
        {
            // The template can share a frozen brush. Each reflection needs its own visual.
            var artworkBrush = brush.CloneCurrentValue();
            artworkBrush.Visual = artwork;
            reflection.Fill = artworkBrush;
        }
    }

    private void OnDotClick(object sender, RoutedEventArgs e)
    {
        var index = _dots.IndexOf((ToggleButton)sender);
        if (index >= 0)
        {
            Select(index);
        }
    }

    private void OpenCurrent()
    {
        if (Caption.DataContext is MediaCardViewModel card && OpenCommand?.CanExecute(card) == true)
        {
            OpenCommand.Execute(card);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_posters.Count > 1 && e.Key is (Key.Left or Key.Right))
        {
            Focus();
            Select(WrapIndex(NearestPosition() + (e.Key == Key.Right ? 1 : -1)));
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && ReferenceEquals(e.OriginalSource, this))
        {
            OpenCurrent();
            e.Handled = true;
        }
    }

    private void OnPosterStageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        ResizeStage();
        PositionPosters();
    }

    private void ResizeStage()
    {
        var layoutWidth = UseCompactLayout ? PosterWidth + Math.Max(_posters.Count - 1, 0) * CompactSpacing + 16 : 862;
        var maxScale = _posters.Count == 1 ? 0.82 : 1;
        _layoutScale = Math.Clamp(PosterStage.ActualWidth / layoutWidth, 0.1, maxScale);
        PosterStage.Height = 401 * _layoutScale;
    }

    private void OnRotationToggle(object sender, RoutedEventArgs e) => RestartRotation();

    private void RestartRotation()
    {
        _rotation.Stop();
        if (IsLoaded && IsVisible && _posters.Count > 1 && _press is null && PauseRotation.IsChecked != true)
        {
            _rotation.Start();
        }
    }

}
