using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

    private static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
        "Offset", typeof(double), typeof(PosterCarousel),
        new PropertyMetadata(0d, (sender, _) => ((PosterCarousel)sender).PositionPosters()));

    // The dimensions match CarouselPoster and its rounded clip in the template.
    private const double PosterWidth = 210;
    private const double PosterHeight = 315;
    private const double Spacing = 120;
    private readonly DispatcherTimer _rotation = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly List<Button> _posters = [];
    private readonly List<ToggleButton> _dots = [];
    private int _active;
    private int? _target;
    private Point? _press;
    private bool _dragging;
    private bool _rebuildQueued;
    private double _layoutScale = 1;

    public PosterCarousel()
    {
        InitializeComponent();
        _rotation.Tick += (_, _) =>
        {
            if (CanRotate())
            {
                Move(1);
            }
            else
            {
                _rotation.Stop();
            }
        };
        Loaded += (_, _) => QueueRebuild();
        Unloaded += (_, _) =>
        {
            ClearPress();
            CommitSlide();
            _rotation.Stop();
        };
        IsVisibleChanged += (_, _) => ScheduleRotation();
        MouseEnter += (_, _) => ScheduleRotation();
        MouseLeave += (_, _) => ScheduleRotation();
        IsKeyboardFocusWithinChanged += (_, _) => ScheduleRotation();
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

    private double Offset => (double)GetValue(OffsetProperty);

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
        CommitSlide();
        var currentId = (Caption.DataContext as MediaCardViewModel)?.Id;
        var items = ItemsSource?.ToArray() ?? [];
        _active = Math.Max(0, Array.FindIndex(items, card => card.Id == currentId));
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
        ApplySelection();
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
        PositionPosters();
        ScheduleRotation();
    }

    private void PositionPosters()
    {
        var centerX = (PosterStage.ActualWidth - PosterWidth) / 2;
        var centerY = (PosterStage.Height - PosterHeight) / 2;
        var offset = Offset;
        for (var index = 0; index < _posters.Count; index++)
        {
            var slot = RelativeIndex(index, preferPrevious: offset > 0) + offset;
            var distance = Math.Abs(slot);
            var poster = _posters[index];
            poster.Visibility = distance < 3 ? Visibility.Visible : Visibility.Collapsed;
            if (poster.Visibility == Visibility.Collapsed)
            {
                continue;
            }
            var scale = (1 - 0.14 * Math.Min(distance, 2)) * _layoutScale;
            var transform = (TransformGroup)poster.RenderTransform;
            var size = (ScaleTransform)transform.Children[0];
            var translation = (TranslateTransform)transform.Children[1];
            size.ScaleX = size.ScaleY = scale;
            translation.X = slot * Spacing * _layoutScale;
            Canvas.SetLeft(poster, centerX);
            Canvas.SetTop(poster, centerY);
            Panel.SetZIndex(poster, (int)((3 - distance) * 1000));
            poster.Opacity = Math.Clamp(3 - distance, 0, 1);
        }
    }

    private int RelativeIndex(int index, bool preferPrevious = false)
    {
        var count = _posters.Count;
        var forward = (index - _active + count) % count;
        var backward = count - forward;
        return forward > backward || preferPrevious && forward == backward ? -backward : forward;
    }

    private void Move(int direction)
    {
        if (_posters.Count < 2)
        {
            return;
        }
        CommitSlideIfPending();
        SlideTo((_active + direction + _posters.Count) % _posters.Count, direction);
    }

    private void Select(int index)
    {
        CommitSlideIfPending();
        SlideTo(index, RelativeIndex(index));
    }

    private void SlideTo(int index, int direction)
    {
        _rotation.Stop();
        _target = index;
        if (!SystemParameters.ClientAreaAnimation || Math.Abs(direction) > 1 || direction == 0 && Offset == 0)
        {
            CommitSlide();
            return;
        }
        var animation = new DoubleAnimation(Offset, -direction, TimeSpan.FromMilliseconds(290))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        animation.Completed += (_, _) => CommitSlide();
        BeginAnimation(OffsetProperty, animation);
    }

    private void CommitSlideIfPending()
    {
        if (_target.HasValue)
        {
            CommitSlide();
        }
    }

    private void CommitSlide()
    {
        if (_target is { } target)
        {
            _target = null;
            _active = target;
        }
        BeginAnimation(OffsetProperty, null);
        SetCurrentValue(OffsetProperty, 0d);
        ApplySelection();
    }

    private void OnPosterPress(object sender, MouseButtonEventArgs e)
    {
        if (_posters.Count > 1)
        {
            CommitSlideIfPending();
            _press = e.GetPosition(PosterStage);
            _rotation.Stop();
        }
    }

    private void OnPosterMove(object sender, MouseEventArgs e)
    {
        if (_press is not { } anchor || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }
        var delta = e.GetPosition(PosterStage) - anchor;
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
        SetCurrentValue(OffsetProperty, Math.Clamp(delta.X / (Spacing * _layoutScale), -1, 1));
    }

    private void OnPosterRelease(object sender, MouseButtonEventArgs e)
    {
        var dragged = _dragging;
        ClearPress();
        if (!dragged)
        {
            ScheduleRotation();
            return;
        }
        e.Handled = true;
        if (Math.Abs(Offset) >= 0.30)
        {
            Move(Offset < 0 ? 1 : -1);
        }
        else
        {
            SlideTo(_active, 0);
        }
    }

    private void OnPosterCaptureLost(object sender, MouseEventArgs e)
    {
        if (_dragging && ReferenceEquals(e.OriginalSource, PosterStage))
        {
            ClearPress();
            CommitSlide();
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
        if (e.Key is Key.Left or Key.Right)
        {
            Focus();
            Move(e.Key == Key.Right ? 1 : -1);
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
        _layoutScale = Math.Clamp(e.NewSize.Width / 650, 0.1, 1);
        PosterStage.Height = 327 * _layoutScale;
        PositionPosters();
    }

    private void OnRotationToggle(object sender, RoutedEventArgs e) => ScheduleRotation();

    private void ScheduleRotation()
    {
        _rotation.Stop();
        if (CanRotate())
        {
            _rotation.Start();
        }
    }

    private bool CanRotate() => IsLoaded && IsVisible && _posters.Count > 1 && _target is null && !_dragging
        && !IsMouseOver && PauseRotation.IsChecked != true
        && !(IsKeyboardFocusWithin && InputManager.Current.MostRecentInputDevice is KeyboardDevice);
}
