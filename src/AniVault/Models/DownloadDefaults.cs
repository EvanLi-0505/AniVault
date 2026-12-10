using System.Text.Json;
using AniVault.Services;

namespace AniVault.Models;

internal sealed record DownloadDefaults(string? Folder = null, bool ReuseFolder = false, bool Archive = false)
{
    private const string Key = "playback.downloadDefaults";
    internal const string LastFolderKey = "playback.lastDownloadFolder";

    internal static async Task<DownloadDefaults> LoadAsync(ISettingsService settings)
    {
        var json = await settings.GetAsync(Key);
        try
        {
            return json is null ? new() : JsonSerializer.Deserialize<DownloadDefaults>(json) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    internal Task SaveAsync(ISettingsService settings) => settings.SetAsync(Key, JsonSerializer.Serialize(this));
}
