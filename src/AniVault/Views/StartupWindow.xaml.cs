using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AniVault.Views;

public partial class StartupWindow : Window
{
    private bool _dismissed;

    public StartupWindow()
    {
        InitializeComponent();
        if (!SystemParameters.ClientAreaAnimation)
        {
            LoadingBar.Visibility = Visibility.Collapsed;
            return;
        }

        LoadingBar.IsIndeterminate = true;
        var duration = new Duration(TimeSpan.FromMilliseconds(320));
        Logo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 1, duration));
        var scale = (ScaleTransform)Logo.RenderTransform;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.84, 1, duration));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.84, 1, duration));
    }

    public void Dismiss()
    {
        _dismissed = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        e.Cancel = !_dismissed;
    }
}
