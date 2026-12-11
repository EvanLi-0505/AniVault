using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AniVault.Playback;

public sealed record PlaybackSourceCard(string Id, PlaybackSource Source, bool Enabled,
    BuiltInPlaybackSource? BuiltIn = null, CustomPlaybackSource? Custom = null, string? AnimeFlowKey = null)
{
    public string? IconPng => BuiltIn?.IconPng ?? Custom?.IconPng;
}

public sealed partial class PlaybackCatalog
{
    internal const int MaxCustomSources = 8;
    private const string SourceOrderKey = "playback.sourceOrder";
    private const string DefaultSourceKey = "playback.defaultSourceId";

    public Task<string?> GetDefaultSourceIdAsync() => settings.GetAsync(DefaultSourceKey);

    public async Task<bool> SetDefaultSourceAsync(string? id)
    {
        if (id is not null && !(await GetSourceCardsAsync()).Any(card => card.Id == id && card.Enabled))
        {
            return false;
        }
        await settings.SetAsync(DefaultSourceKey, id);
        return true;
    }

    public async Task<IReadOnlyList<PlaybackSourceCard>> GetSourceCardsAsync()
    {
        var custom = await GetCustomSourcesAsync();
        var builtIn = await GetBuiltInSourcesAsync();
        var animeFlow = await ReadAnimeFlowSourcesAsync();
        var cards = custom.Select(source => new PlaybackSourceCard("custom:" + source.Id, AsPlaybackSource(source),
                !source.Disabled, Custom: source))
            .Concat(builtIn.Select(source => new PlaybackSourceCard("built-in:" + source.Id, source.Current,
                source.Enabled, BuiltIn: source)))
            .Concat(animeFlow.Select(item => new PlaybackSourceCard("animeflow:" + item.Key, AsPlaybackSource(item.Source),
                !item.Source.Disabled, Custom: item.Source, AnimeFlowKey: item.Key)));
        var order = DeserializeRemembered<string[]>(await settings.GetAsync(SourceOrderKey)) ?? [];
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < order.Length; index++)
        {
            if (order[index] is { Length: > 0 } id)
            {
                ranks.TryAdd(id, index);
            }
        }
        return cards.OrderBy(card => ranks.GetValueOrDefault(card.Id, int.MaxValue)).ToArray();
    }

    public Task SaveSourceOrderAsync(IReadOnlyList<string> ids)
        => settings.SetAsync(SourceOrderKey, JsonSerializer.Serialize(ids.Distinct(StringComparer.Ordinal)));

    private static PlaybackSource AsPlaybackSource(CustomPlaybackSource source) => source.BrowserOnly
        ? new(source.Name, null, null, source.UrlTemplate, IsPreset: source.IsPreset)
        : new(source.Name, null, source.UrlTemplate, IsPreset: source.IsPreset,
            AutoLoadEpisodes: source.IsPreset && source.AutoLoadEpisodes);

    private static CustomPlaybackSource[] AssignCustomIds(IEnumerable<CustomPlaybackSource> sources)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        return sources.Select((source, index) =>
        {
            if (source.Id is { Length: > 0 and <= 100 } id && ids.Add(id))
            {
                return source;
            }

            // Older libraries lack IDs. Keep repeated reads stable until a user saves those entries.
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{index}\n{source.Name}\n{source.UrlTemplate}"));
            var generated = "legacy-" + Convert.ToHexString(hash);
            while (!ids.Add(generated))
            {
                generated = Guid.NewGuid().ToString("N");
            }
            return source with { Id = generated };
        }).ToArray();
    }
}
