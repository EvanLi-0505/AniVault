using System.Diagnostics;

namespace AniVault.Playback;

public interface IPlaybackLauncher
{
    /// <summary>Opens a validated HTTPS address after rechecking the online viewing preference.</summary>
    Task<bool> OpenAsync(Uri url);
}

public sealed class PlaybackLauncher(IPlaybackCatalog catalog) : IPlaybackLauncher
{
    public async Task<bool> OpenAsync(Uri url)
    {
        if (!await catalog.IsEnabledAsync() || PlaybackCatalog.TryHttpsUrl(url.OriginalString) is not { } https)
        {
            return false;
        }

        Process.Start(new ProcessStartInfo(https.AbsoluteUri) { UseShellExecute = true });
        return true;
    }
}
