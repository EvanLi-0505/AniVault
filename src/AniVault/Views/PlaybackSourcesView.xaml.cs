using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class PlaybackSourcesView : UserControl
{
    private const string SourceDragFormat = "AniVault.PlaybackSourceCard";
    private Point _dragStart;
    private UIElement? _dragHandle;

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

    private void DragMove(object sender, MouseEventArgs e)
    {
        if (_dragHandle != sender || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }
        var travel = e.GetPosition(this) - _dragStart;
        if (Math.Abs(travel.Y) >= SystemParameters.MinimumVerticalDragDistance
            && sender is FrameworkElement { DataContext: SourceCardRow row } handle)
        {
            _dragHandle = null;
            DragDrop.DoDragDrop(handle, new DataObject(SourceDragFormat, row.Card.Id), DragDropEffects.Move);
        }
    }

    private void SourceDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(SourceDragFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private async void SourceDrop(object sender, DragEventArgs e)
    {
        if (DataContext is PlaybackSettingsViewModel model
            && sender is Border { DataContext: SourceCardRow row } target
            && e.Data.GetData(SourceDragFormat) is string id)
        {
            e.Handled = true;
            await model.MoveAsync(id, row.Card.Id, after: e.GetPosition(target).Y >= target.ActualHeight / 2);
        }
    }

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
