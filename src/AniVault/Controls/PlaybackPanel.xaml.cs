using System.Windows.Controls;
using AniVault.ViewModels;

namespace AniVault.Controls;

public partial class PlaybackPanel : UserControl
{
    public PlaybackPanel()
    {
        InitializeComponent();
        Unloaded += (_, _) =>
        {
            if (DataContext is PlaybackViewModel playback)
            {
                playback.CancelLookupCommand.Execute(null);
            }
        };
    }
}
