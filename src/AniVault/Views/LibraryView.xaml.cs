using System;
using System.Windows;
using System.Windows.Controls;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class LibraryView : UserControl
{
    // One MediaCard (172) plus its 7 + 7 side margins.
    private const double PosterSlotWidth = 186;
    private const double LibraryCardSlotWidth = 330;

    public LibraryView()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Fixes the grid at a whole number of card columns and tells the view model how many, so a
    /// page is always a whole number of rows (no half-empty last row before the pager).
    /// </summary>
    private void OnCardAreaSizeChanged(object sender, SizeChangedEventArgs e)
        => UpdateColumns(e.NewSize.Width);

    private void OnPageDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        => UpdateColumns(CardArea?.ActualWidth ?? 0);

    private void UpdateColumns(double width)
    {
        if (width <= 0 || DataContext is not LibraryViewModel vm)
        {
            return;
        }

        // Always leave room for the vertical scrollbar, whether or not it is showing: otherwise
        // its appearing could remove a column, which changes the page, which could hide it again.
        var usable = width - SystemParameters.VerticalScrollBarWidth;
        var cardSlotWidth = vm.IsLibraryPage ? LibraryCardSlotWidth : PosterSlotWidth;
        var columns = Math.Max(1, (int)Math.Floor(usable / cardSlotWidth));

        CardGrid.MaxWidth = columns * cardSlotWidth;
        vm.SetColumns(columns);
    }
}
