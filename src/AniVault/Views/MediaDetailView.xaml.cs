using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using AniVault.ViewModels;

namespace AniVault.Views;

public partial class MediaDetailView : UserControl
{
    public MediaDetailView()
    {
        InitializeComponent();
        Unloaded += (_, _) => (DataContext as MediaDetailViewModel)?.RefreshMetadataCommand.Cancel();
    }

    private void PlayEpisodeCheckEffect(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { IsChecked: true } check || !SystemParameters.ClientAreaAnimation)
        {
            return;
        }
        if (check.Template.FindName("CheckPulse", check) is Border pulse)
        {
            var scale = new ScaleTransform();
            pulse.RenderTransform = scale;
            pulse.BeginAnimation(OpacityProperty, Motion(.8, 0, 360));
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion(.85, 1.7, 360));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, Motion(.85, 1.7, 360));
        }

        if (DataContext is MediaDetailViewModel vm && vm.Episodes.Count > 0 && vm.Episodes.All(row => row.IsWatched))
        {
            PlayFirework();
        }
    }

    private void PlayFirework()
    {
        EpisodeFirework.Children.Clear();
        var brushes = new[] { "Brush.Primary", "Brush.Star", "Brush.StatusCompleted", "Brush.Favorite" };
        for (var i = 0; i < 16; i++)
        {
            var angle = i * Math.Tau / 16;
            var distance = i % 2 == 0 ? 82 : 45;
            var travel = new TranslateTransform();
            var spark = new Ellipse { Width = 5, Height = 5, RenderTransform = travel, Opacity = 0 };
            spark.SetResourceReference(Shape.FillProperty, brushes[i % brushes.Length]);
            EpisodeFirework.Children.Add(spark);
            var fade = Motion(1, 0, 700);
            fade.Completed += (_, _) => EpisodeFirework.Children.Remove(spark);
            spark.BeginAnimation(OpacityProperty, fade);
            travel.BeginAnimation(TranslateTransform.XProperty, Motion(0, Math.Cos(angle) * distance, 700));
            travel.BeginAnimation(TranslateTransform.YProperty, Motion(0, Math.Sin(angle) * distance, 700));
        }
    }

    private static DoubleAnimation Motion(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
}
