using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace AniVault.Controls;

/// <summary>
/// Search-as-you-type box with a 🔍 icon, a placeholder, and a ✕ / Esc clear. Used by the Tags
/// page and the filter panel's tag list. <see cref="Text"/> binds two-way by default.
/// </summary>
public partial class SearchBox : UserControl
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(SearchBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault)
        {
            DefaultUpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
        });

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(
        nameof(Placeholder), typeof(string), typeof(SearchBox), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty ClearTooltipProperty = DependencyProperty.Register(
        nameof(ClearTooltip), typeof(string), typeof(SearchBox), new PropertyMetadata(string.Empty));

    public static readonly DependencyProperty BoxHeightProperty = DependencyProperty.Register(
        nameof(BoxHeight), typeof(double), typeof(SearchBox), new PropertyMetadata(34.0));

    public static readonly DependencyProperty IsPillProperty = DependencyProperty.Register(
        nameof(IsPill), typeof(bool), typeof(SearchBox), new PropertyMetadata(false));

    public SearchBox()
    {
        InitializeComponent();
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public string ClearTooltip
    {
        get => (string)GetValue(ClearTooltipProperty);
        set => SetValue(ClearTooltipProperty, value);
    }

    public double BoxHeight
    {
        get => (double)GetValue(BoxHeightProperty);
        set => SetValue(BoxHeightProperty, value);
    }

    public bool IsPill
    {
        get => (bool)GetValue(IsPillProperty);
        set => SetValue(IsPillProperty, value);
    }

    private void OnBoxMouseDown(object sender, MouseButtonEventArgs e) => Input.Focus();

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        SetCurrentValue(TextProperty, string.Empty);
        Input.Focus();
    }

    private void OnInputPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !string.IsNullOrEmpty(Text))
        {
            SetCurrentValue(TextProperty, string.Empty);
            e.Handled = true;
        }
    }
}
