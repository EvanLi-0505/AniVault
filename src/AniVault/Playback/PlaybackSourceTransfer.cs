using System.Text.Json;

namespace AniVault.Playback;

internal static class PlaybackSourceTransfer
{
    private const string Format = "AniVault.PlaybackSource.V1";

    private sealed record Transfer(string Format, string Name, string Address, bool BrowserOnly);

    internal static string Serialize(CustomPlaybackSource source)
        => JsonSerializer.Serialize(new Transfer(Format, source.Name, source.UrlTemplate, source.BrowserOnly));

    internal static CustomPlaybackSource? Deserialize(string text)
    {
        if (text.Length > 16000)
        {
            return null;
        }
        try
        {
            if (JsonSerializer.Deserialize<Transfer>(text) is { Format: Format } value)
            {
                var source = new CustomPlaybackSource(value.Name, value.Address, value.BrowserOnly);
                if (IsShareable(source))
                {
                    return source;
                }
            }
        }
        catch (JsonException)
        {
            // Reject clipboard content that is not a supported AniVault source.
        }
        return null;
    }

    internal static bool IsShareable(CustomPlaybackSource source)
    {
        const string marker = "anivaulttitleplaceholder";
        if (!PlaybackCatalog.IsValidSource(source)
            || PlaybackCatalog.TryHttpsUrl(source.UrlTemplate.Replace("{title}", marker)) is not
                { HostNameType: UriHostNameType.Dns, IsLoopback: false } uri)
        {
            return false;
        }

        // Share public templates and blank/placeholder query values. Static query values
        // can hold tokens even when an endpoint uses a custom parameter name.
        return uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .All(part => part.Split('=', 2) is [_, "" or marker]);
    }
}
