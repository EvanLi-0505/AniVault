using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using AniVault.Metadata.Providers;
using AniVault.Models;
using AniVault.Services;

namespace AniVault.Metadata;

public sealed record AnimeFlowDirectoryEntry(string Key, string Name, string Version, Uri? Website = null);

public sealed record AnimeFlowDirectorySnapshot(bool Enabled, IReadOnlyList<AnimeFlowDirectoryEntry> Entries, bool Partial = false);

public interface IAnimeFlowDirectoryClient
{
    Task<AnimeFlowDirectorySnapshot> ReadAsync(IReadOnlySet<string> installedKeys, CancellationToken ct);
}

public sealed class AnimeFlowDirectoryClient(IHttpClientFactory clients, ISettingsService settings) : IAnimeFlowDirectoryClient
{
    internal const int EntryLimit = 100;
    private const string DirectoryUrl = "https://raw.githubusercontent.com/openAnimeFlow/animeFlow-assets/main/plugins/";
    private readonly ProviderHttp _http = new(clients, "AnimeFlow", maxJsonBytes: 256 * 1024);

    public async Task<AnimeFlowDirectorySnapshot> ReadAsync(IReadOnlySet<string> installedKeys, CancellationToken ct)
    {
        if (!await settings.GetBoolAsync(SettingKeys.OnlineSearchEnabled, SettingKeys.DefaultOnlineSearchEnabled, ct).ConfigureAwait(false))
        {
            return new(false, []);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var token = deadline.Token;
        using var operation = ProviderRequestPolicy.Begin("animeflow-directory", ProviderStage.Metadata, allowBrowserRetry: true);
        using var index = await _http.GetJsonAsync(DirectoryUrl + "index.json", token).ConfigureAwait(false);
        var entries = ReadIndex(index.RootElement);
        var partial = false;
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (installedKeys.Contains(entry.Key))
            {
                continue;
            }

            try
            {
                using var document = await _http.GetJsonAsync(DirectoryUrl + entry.Key, token).ConfigureAwait(false);
                entries[i] = entry with { Website = ReadWebsite(Field(document.RootElement, "baseUrl")) };
                partial |= entries[i].Website is null;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                partial = true;
                break;
            }
            catch (MetadataProviderException ex) when (ex.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests)
            {
                partial = true;
                break;
            }
            catch (Exception ex) when (ex is MetadataProviderException or IOException)
            {
                partial = true;
            }
        }
        ct.ThrowIfCancellationRequested();
        return new(true, entries, partial);
    }

    private static List<AnimeFlowDirectoryEntry> ReadIndex(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("Unsupported AnimeFlow directory format.");
        }

        var entries = new List<AnimeFlowDirectoryEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in root.EnumerateArray().Take(EntryLimit))
        {
            if (Field(row, "path") is { } key && IsEntryKey(key) && Field(row, "name") is { Length: > 0 and <= 80 } name
                && seen.Add(key))
            {
                var version = Field(row, "version");
                entries.Add(new(key, name, version is { Length: <= 32 } ? version : string.Empty));
            }
        }
        return entries;
    }

    internal static bool IsEntryKey(string key)
        => key.Length is > 5 and <= 64 && key.EndsWith(".json", StringComparison.Ordinal)
           && !string.Equals(key, "index.json", StringComparison.OrdinalIgnoreCase)
           && key[..^5].All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    internal static Uri? ReadWebsite(string? address)
        => address is { Length: > 0 and <= 2048 } && !address.Contains('{') && !address.Contains('}')
           && Uri.TryCreate(address, UriKind.Absolute, out var uri)
           && uri is { Scheme: "https", UserInfo.Length: 0, IsLoopback: false, HostNameType: UriHostNameType.Dns,
               Query.Length: 0, Fragment.Length: 0 }
           && uri.IdnHost.TrimEnd('.').Contains('.')
           && !new[] { ".local", ".localhost", ".internal", ".lan" }.Any(suffix =>
               uri.IdnHost.TrimEnd('.').EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            ? uri : null;

    private static string? Field(JsonElement row, string name)
        => row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() : null;
}
