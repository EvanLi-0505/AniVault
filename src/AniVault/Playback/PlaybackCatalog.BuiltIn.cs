using System.Text.Json;
using System.Text.Json.Serialization;

namespace AniVault.Playback;

public sealed record BuiltInPlaybackOptions(string? Address = null, string? ApiOrigin = null, bool Disabled = false,
    bool IsPreset = false, bool AutoLoadEpisodes = false, bool Hidden = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IconPng = null);

public sealed record BuiltInPlaybackSource(PlaybackSource Original, PlaybackSource Current, bool ConfiguredEnabled, bool Hidden = false,
    string? IconPng = null)
{
    public string Id => Original.NameKey ?? Original.ChannelId!;
    public bool Enabled => ConfiguredEnabled && !Hidden;
}

public sealed partial class PlaybackCatalog
{
    private const string BuiltInSettingsKey = "playback.builtInSources";
    private readonly SemaphoreSlim _builtInWriteGate = new(1);

    public async Task<IReadOnlyList<BuiltInPlaybackSource>> GetBuiltInSourcesAsync()
    {
        var options = await ReadBuiltInOptionsAsync();
        return BuiltInSources.Select(source => ApplyBuiltInOptions(source, options.GetValueOrDefault(SourceId(source)))).ToArray();
    }

    public async Task<bool> SaveBuiltInSourceAsync(string id, BuiltInPlaybackOptions options)
    {
        var source = BuiltInSources.FirstOrDefault(candidate => SourceId(candidate) == id);
        if (source is null || !IsValidBuiltInOptions(source, options))
        {
            return false;
        }

        await UpdateBuiltInOptionsAsync(id, current => options with { Hidden = current.Hidden });
        return true;
    }

    public Task SetBuiltInHiddenAsync(string id, bool hidden)
        => BuiltInSources.Any(candidate => SourceId(candidate) == id)
            ? UpdateBuiltInOptionsAsync(id, current => current with { Hidden = hidden })
            : Task.CompletedTask;

    private async Task UpdateBuiltInOptionsAsync(string id, Func<BuiltInPlaybackOptions, BuiltInPlaybackOptions> update)
    {
        await _builtInWriteGate.WaitAsync();
        try
        {
            var saved = await ReadBuiltInOptionsAsync();
            var options = update(saved.GetValueOrDefault(id) ?? new());
            if (options == new BuiltInPlaybackOptions())
            {
                saved.Remove(id);
            }
            else
            {
                saved[id] = options;
            }
            await settings.SetAsync(BuiltInSettingsKey, saved.Count == 0 ? null : JsonSerializer.Serialize(saved));
        }
        finally
        {
            _builtInWriteGate.Release();
        }
    }

    private static string SourceId(PlaybackSource source) => source.NameKey ?? source.ChannelId!;

    private async Task<Dictionary<string, BuiltInPlaybackOptions>> ReadBuiltInOptionsAsync(CancellationToken ct = default)
    {
        var json = await settings.GetAsync(BuiltInSettingsKey, ct);
        if (json is not null)
        {
            try
            {
                return JsonSerializer.Deserialize<Dictionary<string, BuiltInPlaybackOptions>>(json) ?? [];
            }
            catch (JsonException)
            {
                // Use the shipped settings if a saved preference is malformed.
            }
        }

        return [];
    }

    private static BuiltInPlaybackSource ApplyBuiltInOptions(PlaybackSource source, BuiltInPlaybackOptions? options)
    {
        if (options is null || !IsValidBuiltInOptions(source, options))
        {
            return new(source, source, true, IconPng: options?.IconPng);
        }
        var browser = options.Address is not { } address ? source.BrowserTemplate
            : source.Provider == PlaybackProvider.None ? address
            : ReplaceOrigin(source, address);
        var modified = source with
        {
            BrowserTemplate = browser,
            ApiOrigin = options.ApiOrigin ?? source.ApiOrigin,
            IsPreset = options.IsPreset,
            AutoLoadEpisodes = options.IsPreset && options.AutoLoadEpisodes && !source.IsBrowserOnly,
        };
        return new(source, modified, !options.Disabled, options.Hidden, options.IconPng);
    }

    private static bool IsValidBuiltInOptions(PlaybackSource source, BuiltInPlaybackOptions options)
        => (options.Address is null || (source.Provider == PlaybackProvider.None
            ? IsValidSource(new CustomPlaybackSource(source.Name, options.Address, BrowserOnly: true))
            : IsHttpsOrigin(options.Address)))
        && (options.ApiOrigin is null || source.ApiOrigin is not null && IsHttpsOrigin(options.ApiOrigin));

    private static bool IsHttpsOrigin(string value)
        => value.Length <= 2048 && TryHttpsUrl(value) is
            { HostNameType: UriHostNameType.Dns, IsLoopback: false, AbsolutePath: "/", Query.Length: 0, Fragment.Length: 0 };

    private static string ReplaceOrigin(PlaybackSource source, string address)
    {
        var original = source.WebsiteOrigin!.GetLeftPart(UriPartial.Authority);
        return TryHttpsUrl(address)!.GetLeftPart(UriPartial.Authority) + source.BrowserTemplate![original.Length..];
    }
}
