using System.Windows;
using AniVault.Views;

namespace AniVault.Services;

/// <summary>
/// Opens the read-only "rating rubric" window. Lives in the composition root so ViewModels
/// can show it without referencing a View type. Everything is offline / static.
/// </summary>
public interface IRatingGuideService
{
    void Show();
}

public sealed class RatingGuideService : IRatingGuideService
{
    private RatingGuideWindow? _guide;

    public void Show()
    {
        if (_guide is not null)
        {
            if (_guide.WindowState == WindowState.Minimized)
            {
                _guide.WindowState = WindowState.Normal;
            }

            _guide.Activate();
            return;
        }

        var guide = new RatingGuideWindow { Owner = Application.Current.MainWindow };
        guide.Closed += (_, _) => _guide = null;
        guide.Show();
        _guide = guide;
    }
}
