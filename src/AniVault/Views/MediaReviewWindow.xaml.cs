using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AniVault.Services;
using AniVault.Utilities;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class MediaReviewWindow : Window
{
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };

    public MediaReviewWindow()
    {
        InitializeComponent();
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            Preview.Document = MarkdownFlow.Build(Editor.Text);
        };
        Loaded += (_, _) =>
        {
            Editor.Focus();
            QueuePreview();
        };
        Closed += (_, _) => _previewTimer.Stop();
    }

    private void SchedulePreview(object sender, TextChangedEventArgs e) => QueuePreview();

    private void PreviewVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) => QueuePreview();

    private void QueuePreview()
    {
        _previewTimer.Stop();
        if (IsLoaded && Preview.IsVisible)
        {
            _previewTimer.Start();
        }
    }

    private void ApplyFormat(object sender, RoutedEventArgs e)
    {
        var marker = (string)((Button)sender).Tag;
        var start = Editor.SelectionStart;
        var length = Editor.SelectionLength;
        if (marker == "**")
        {
            Editor.SelectedText = marker + Editor.SelectedText + marker;
            Editor.Select(start + marker.Length, length);
        }
        else
        {
            var lineStart = start == 0 ? 0 : Editor.Text.LastIndexOf('\n', start - 1) + 1;
            Editor.Select(lineStart, start + length - lineStart);
            Editor.SelectedText = marker + Editor.SelectedText;
            Editor.Select(start + marker.Length, length);
        }

        Editor.Focus();
    }

    private void CloseClicked(object sender, RoutedEventArgs e) => Close();

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || DataContext is not MediaReviewViewModel vm)
        {
            return;
        }

        if (vm.IsBusy)
        {
            e.Cancel = true;
            return;
        }
        if (!vm.HasChanges)
        {
            return;
        }

        var choice = vm.AskBeforeClosing();
        e.Cancel = choice != DialogChoice.Secondary;
        if (choice == DialogChoice.Primary && await vm.TrySaveAsync())
        {
            // SQLite may complete synchronously. Let the cancelled close finish before closing again.
            await Dispatcher.Yield();
            Close();
        }
    }
}
