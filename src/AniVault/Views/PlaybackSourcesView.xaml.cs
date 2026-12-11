using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class PlaybackSourcesView : UserControl
{
    private const string SourceDragFormat = "AniVault.PlaybackSourceCard";
    private Point _dragStart;
    private UIElement? _dragHandle;
    private DragRow[] _dragRows = [];
    private int _dragIndex = -1;
    private int _dropIndex = -1;
    private double _anchor;
    private bool _animateDrag;

    private sealed record DragRow(string Id, FrameworkElement Container, double Top, double Height, TranslateTransform Offset);

    public PlaybackSourcesView() => InitializeComponent();

    private void ViewUnloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is PlaybackSettingsViewModel model)
        {
            model.ReadAnimeFlowCommand.Cancel();
        }
    }

    private void DragStart(object sender, MouseButtonEventArgs e)
    {
        _dragHandle = (UIElement)sender;
        _dragStart = e.GetPosition(this);
    }

    private async void DragMove(object sender, MouseEventArgs e)
    {
        if (_dragHandle != sender || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }
        var travel = e.GetPosition(this) - _dragStart;
        if (Math.Abs(travel.Y) >= SystemParameters.MinimumVerticalDragDistance
            && sender is FrameworkElement { DataContext: SourceCardRow row } handle
            && DataContext is PlaybackSettingsViewModel model)
        {
            _dragHandle = null;
            _dragRows = model.VisibleCards.Select(card =>
                SourceCards.ItemContainerGenerator.ContainerFromItem(card) is FrameworkElement container
                    ? new DragRow(card.Card.Id, container, container.TranslatePoint(new Point(), SourceCards).Y,
                        container.ActualHeight, new TranslateTransform()) : null)
                .OfType<DragRow>().ToArray();
            _dragIndex = Array.FindIndex(_dragRows, item => item.Id == row.Card.Id);
            if (_dragIndex < 0)
            {
                _dragRows = [];
                return;
            }

            _dropIndex = _dragIndex;
            _anchor = TranslatePoint(_dragStart, SourceCards).Y;
            _animateDrag = SystemParameters.ClientAreaAnimation;
            foreach (var item in _dragRows)
            {
                item.Container.RenderTransform = item.Offset;
            }
            var dragged = _dragRows[_dragIndex].Container;
            dragged.Opacity = 0.82;
            Panel.SetZIndex(dragged, 1);
            try
            {
                var result = DragDrop.DoDragDrop(handle, new DataObject(SourceDragFormat, row.Card.Id), DragDropEffects.Move);
                if (result == DragDropEffects.Move && _dropIndex != _dragIndex)
                {
                    await model.MoveAsync(row.Card.Id, _dragRows[_dropIndex].Id, after: _dropIndex > _dragIndex);
                }
            }
            finally
            {
                dragged.ClearValue(OpacityProperty);
                dragged.ClearValue(Panel.ZIndexProperty);
                foreach (var item in _dragRows)
                {
                    item.Container.ClearValue(RenderTransformProperty);
                }
                _dragRows = [];
                _dragIndex = _dropIndex = -1;
            }
        }
    }

    private void SourceDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        e.Handled = true;
        if (_dragIndex < 0 || !Equals(e.Data.GetData(SourceDragFormat), _dragRows[_dragIndex].Id))
        {
            return;
        }

        e.Effects = DragDropEffects.Move;
        var pointer = e.GetPosition(SourceCards).Y;
        var dragged = _dragRows[_dragIndex];
        var availableTravel = Math.Max(0, SourceCards.ActualHeight - dragged.Height);
        dragged.Offset.Y = Math.Clamp(pointer - _anchor, -dragged.Top, availableTravel - dragged.Top);
        var slot = Array.FindIndex(_dragRows, row => pointer < row.Top + row.Height / 2);
        slot = slot < 0 ? _dragRows.Length : slot;
        var destination = slot > _dragIndex ? slot - 1 : slot;
        if (destination == _dropIndex)
        {
            return;
        }

        _dropIndex = destination;
        for (var index = 0; index < _dragRows.Length; index++)
        {
            if (index == _dragIndex)
            {
                continue;
            }
            var offset = _dragRows[index].Offset;
            var next = index > _dragIndex && index <= destination ? -dragged.Height
                : index < _dragIndex && index >= destination ? dragged.Height : 0;
            if (next == (double)offset.GetAnimationBaseValue(TranslateTransform.YProperty))
            {
                continue;
            }
            var previous = offset.Y;
            offset.Y = next;
            if (_animateDrag)
            {
                offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(previous, next, TimeSpan.FromMilliseconds(145))
                {
                    FillBehavior = FillBehavior.Stop,
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                });
            }
        }
    }

    private void SourceDrop(object sender, DragEventArgs e) => SourceDragOver(sender, e);

    private async void MoveCardUp(object sender, RoutedEventArgs e) => await MoveCardAsync((Button)sender, -1);

    private async void MoveCardDown(object sender, RoutedEventArgs e) => await MoveCardAsync((Button)sender, 1);

    private async Task MoveCardAsync(Button button, int direction)
    {
        if (DataContext is not PlaybackSettingsViewModel model || button.DataContext is not SourceCardRow row)
        {
            return;
        }

        var hadFocus = button.IsKeyboardFocused;
        await model.MoveAdjacentAsync(row.Card.Id, direction);
        if (!hadFocus)
        {
            return;
        }

        // Saving the order rebuilds the item containers. Restore focus on the moved card.
        await Dispatcher.InvokeAsync(() =>
        {
            if (!IsVisible || Window.GetWindow(this) is not { IsActive: true })
            {
                return;
            }

            var moved = model.VisibleCards.FirstOrDefault(item => item.Card.Id == row.Card.Id);
            if (moved is not null && SourceCards.ItemContainerGenerator.ContainerFromItem(moved) is ContentPresenter presenter
                && SourceCards.ItemTemplate.FindName(button.Name, presenter) is Button replacement)
            {
                replacement.Focus();
            }
        }, DispatcherPriority.Loaded);
    }

    private void CopyClicked(object sender, RoutedEventArgs e)
    {
        if (DataContext is PlaybackSettingsViewModel model && sender is Button { DataContext: SourceCardRow row }
            && model.CopyCard(row) is { } text)
        {
            try
            {
                Clipboard.SetText(text);
                model.CopyCompleted();
            }
            catch (ExternalException)
            {
                model.ClipboardUnavailable();
            }
        }
    }

    private void PasteClicked(object sender, RoutedEventArgs e)
    {
        if (DataContext is PlaybackSettingsViewModel model)
        {
            try
            {
                model.PasteCard(Clipboard.GetText());
            }
            catch (ExternalException)
            {
                model.ClipboardUnavailable();
            }
        }
    }

    private void MoreClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private void EditorVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            for (DependencyObject? element = this; element is not null; element = VisualTreeHelper.GetParent(element))
            {
                if (element is ScrollViewer scroll)
                {
                    scroll.ScrollToTop();
                    break;
                }
            }
        }
    }

    private async void SavePlaybackKey(object sender, RoutedEventArgs e)
    {
        if (DataContext is PlaybackSettingsViewModel model)
        {
            var save = model.SaveYouTubeKeyCommand.ExecuteAsync(PlaybackKey.Password);
            PlaybackKey.Clear();
            await save;
        }
    }
}
