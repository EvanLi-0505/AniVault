using System.Text.Json;
using AniVault.Metadata;

namespace AniVault.Playback;

public enum AnimeFlowEntryStatus { Available, Existing, Duplicate, Unavailable }

public sealed record AnimeFlowPreviewItem(AnimeFlowDirectoryEntry Entry, AnimeFlowEntryStatus Status);

public sealed record AnimeFlowPreview(bool Enabled, IReadOnlyList<AnimeFlowPreviewItem> Entries, bool Partial = false);

public sealed partial class PlaybackCatalog
{
    private const string AnimeFlowSourcesKey = "playback.animeFlowSources";
    private readonly SemaphoreSlim _animeFlowWriteGate = new(1);
    private readonly IAnimeFlowDirectoryClient _animeFlow = animeFlowDirectory ?? new AnimeFlowDirectoryClient(clients, settings);

    private sealed record ImportedAnimeFlowSource(string Key, CustomPlaybackSource Source);

    // File names identify upstream providers across domain changes. Keep the user's configured address.
    private static readonly IReadOnlyDictionary<string, string> AnimeFlowBuiltIns =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["xfdmnext.json"] = "Playback.Xifan",
            ["girigiri.json"] = "Playback.Girigiri",
            ["7sefun.json"] = "Playback.Qisefan",
            ["age.json"] = "Playback.Age",
            ["mutefun.json"] = "Playback.Mutefun",
            ["didahd.json"] = "Playback.Dida",
            ["gpjda.json"] = "Playback.Mengdao",
            ["yishijie.json"] = "Playback.Kiku",
            ["dmbus.json"] = "Playback.AnimeBus",
            ["mgnacg.json"] = "Playback.OrangeAnime",
            ["mxdm.json"] = "Playback.MxAnime",
            ["lmm.json"] = "Playback.LmmAnime",
            ["moonci.json"] = "Playback.Moonci",
            ["akianime.json"] = "Playback.AkiAnime",
            ["anime7.json"] = "Playback.AnimeSeven",
            ["huazidm.json"] = "Playback.HuaziAnime",
            ["dmghg.json"] = "Playback.AnimeRepublicDirectory",
        };

    public async Task<AnimeFlowPreview> PreviewAnimeFlowAsync(CancellationToken ct)
    {
        var cards = await GetSourceCardsAsync();
        var installed = MatchAnimeFlowKeys(cards);
        var snapshot = await _animeFlow.ReadAsync(installed.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase), ct);
        var installedHosts = CollectHosts(cards);
        var previewHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<AnimeFlowPreviewItem>();
        foreach (var entry in snapshot.Entries)
        {
            if (installed.TryGetValue(entry.Key, out var card))
            {
                rows.Add(new(entry with { Website = card.Source.WebsiteOrigin }, AnimeFlowEntryStatus.Existing));
            }
            else if (entry.Website is not { } website)
            {
                rows.Add(new(entry, AnimeFlowEntryStatus.Unavailable));
            }
            else
            {
                var host = HostKey(website);
                var status = installedHosts.Contains(host) ? AnimeFlowEntryStatus.Existing
                    : previewHosts.Add(host) ? AnimeFlowEntryStatus.Available : AnimeFlowEntryStatus.Duplicate;
                rows.Add(new(entry, status));
            }
        }
        return new(snapshot.Enabled, rows, snapshot.Partial);
    }

    public async Task<int> ImportAnimeFlowAsync(IReadOnlyList<AnimeFlowDirectoryEntry> selected)
    {
        await _animeFlowWriteGate.WaitAsync();
        try
        {
            var cards = await GetSourceCardsAsync();
            var keys = MatchAnimeFlowKeys(cards).Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            var hosts = CollectHosts(cards);
            var saved = (await ReadAnimeFlowSourcesAsync()).ToList();
            var previousCount = saved.Count;
            foreach (var entry in selected)
            {
                if (saved.Count >= AnimeFlowDirectoryClient.EntryLimit)
                {
                    break;
                }
                if (!AnimeFlowDirectoryClient.IsEntryKey(entry.Key)
                    || AnimeFlowDirectoryClient.ReadWebsite(entry.Website?.OriginalString) is not { } website)
                {
                    continue;
                }
                var source = new CustomPlaybackSource(entry.Name, website.AbsoluteUri, BrowserOnly: true);
                var host = HostKey(website);
                if (IsValidSource(source) && !keys.Contains(entry.Key) && hosts.Add(host))
                {
                    keys.Add(entry.Key);
                    saved.Add(new(entry.Key, source));
                }
            }
            if (saved.Count > previousCount)
            {
                await WriteAnimeFlowSourcesAsync(saved);
            }
            return saved.Count - previousCount;
        }
        finally
        {
            _animeFlowWriteGate.Release();
        }
    }

    public async Task<bool> SaveAnimeFlowSourceAsync(string key, CustomPlaybackSource source)
    {
        var browser = ForceBrowserSource(source);
        if (!IsValidSource(browser))
        {
            return false;
        }
        await _animeFlowWriteGate.WaitAsync();
        try
        {
            var saved = await ReadAnimeFlowSourcesAsync();
            if (!saved.Any(item => SameKey(item.Key, key)))
            {
                return false;
            }
            await WriteAnimeFlowSourcesAsync(saved.Select(item => SameKey(item.Key, key) ? item with { Source = browser } : item));
            return true;
        }
        finally
        {
            _animeFlowWriteGate.Release();
        }
    }

    public async Task RemoveAnimeFlowSourceAsync(string key)
    {
        await _animeFlowWriteGate.WaitAsync();
        try
        {
            var saved = await ReadAnimeFlowSourcesAsync();
            await WriteAnimeFlowSourcesAsync(saved.Where(item => !SameKey(item.Key, key)));
        }
        finally
        {
            _animeFlowWriteGate.Release();
        }
    }

    private async Task<IReadOnlyList<ImportedAnimeFlowSource>> ReadAnimeFlowSourcesAsync()
    {
        var saved = DeserializeRemembered<ImportedAnimeFlowSource[]>(await settings.GetAsync(AnimeFlowSourcesKey)) ?? [];
        return saved.Where(item => item?.Key is { } key && AnimeFlowDirectoryClient.IsEntryKey(key) && item.Source is not null)
            .Select(item => item with { Source = ForceBrowserSource(item.Source) })
            .Where(item => IsValidSource(item.Source))
            .DistinctBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .Take(AnimeFlowDirectoryClient.EntryLimit).ToArray();
    }

    private Task WriteAnimeFlowSourcesAsync(IEnumerable<ImportedAnimeFlowSource> sources)
        => settings.SetAsync(AnimeFlowSourcesKey, JsonSerializer.Serialize(sources));

    private static CustomPlaybackSource ForceBrowserSource(CustomPlaybackSource source)
        => source with { BrowserOnly = true, IsPreset = false, AutoLoadEpisodes = false, Id = null };

    private static bool SameKey(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private static Dictionary<string, PlaybackSourceCard> MatchAnimeFlowKeys(IReadOnlyList<PlaybackSourceCard> cards)
    {
        var builtIns = cards.Where(card => card.BuiltIn is not null).ToDictionary(card => card.BuiltIn!.Id);
        var matches = new Dictionary<string, PlaybackSourceCard>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, id) in AnimeFlowBuiltIns)
        {
            if (builtIns.TryGetValue(id, out var card))
            {
                matches.Add(key, card);
            }
        }
        foreach (var card in cards.Where(card => card.AnimeFlowKey is not null))
        {
            matches.TryAdd(card.AnimeFlowKey!, card);
        }
        return matches;
    }

    private static HashSet<string> CollectHosts(IEnumerable<PlaybackSourceCard> cards)
        => cards.SelectMany(card => new[] { card.Source.WebsiteOrigin, card.BuiltIn?.Original.WebsiteOrigin,
                TryHttpsUrl(card.Custom?.UrlTemplate.Replace("{title}", "title", StringComparison.Ordinal)) })
            .OfType<Uri>().Select(HostKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string HostKey(Uri website)
    {
        var host = website.IdnHost.TrimEnd('.');
        return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
    }
}
