using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AniVault.Metadata;
using AniVault.Models;
using AniVault.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AniVault.Playback;

public sealed record CustomPlaybackSource(string Name, string UrlTemplate, bool BrowserOnly = false,
    bool IsPreset = false, bool AutoLoadEpisodes = false, string? Id = null, bool Disabled = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IconPng = null)
{
    public override string ToString() => Name;
}
public sealed record PlaybackSource(
    string Name, string? ChannelId, string? UrlTemplate, string? BrowserTemplate = null, string? NameKey = null,
    PlaybackProvider Provider = PlaybackProvider.None, string? ApiOrigin = null,
    bool IsPreset = false, bool AutoLoadEpisodes = false)
{
    public override string ToString() => Name;
    public bool IsBrowserOnly => Provider == PlaybackProvider.None && ChannelId is null && UrlTemplate is null;

    public string? BrowserAddressTemplate => BrowserTemplate ?? (ChannelId is { } channel
        ? $"https://www.youtube.com/channel/{channel}/search?query={{title}}" : null);

    public Uri? BuildBrowserLink(string title)
        => PlaybackCatalog.TryHttpsUrl(BrowserAddressTemplate?.Replace("{title}", Uri.EscapeDataString(title), StringComparison.Ordinal));

    internal Uri? WebsiteOrigin => BuildBrowserLink(string.Empty) is { } address
        ? new Uri(address.GetLeftPart(UriPartial.Authority) + "/") : null;
}
public enum PlaybackProvider { None, Xifan, Girigiri, Sakura, Fengche, SakuraOne, Jibi, Senzhiwu, Fanqie, Haixing, Qisefan, Mutefun, Dida }

public sealed record PlaybackStream(Uri Url, string? Name = null, PlaybackProvider Provider = PlaybackProvider.None,
    int? ProviderEpisodeId = null, int? Height = null);
public sealed record PlaybackEpisode(
    string Title, Uri Url, int? Number = null, IReadOnlyList<PlaybackStream>? Streams = null)
{
    [JsonIgnore]
    public IReadOnlyList<PlaybackStream> NativeStreams => Streams is not null ? Streams
        : PlaybackCatalog.IsDirectMedia(Url) ? [new PlaybackStream(Url)] : [];

    [JsonIgnore]
    public bool CanPlayInApp => NativeStreams.Count > 0;
}
public sealed record PlaybackPlaylist(string Id, string Title)
{
    public override string ToString() => Title;
}
public sealed record PlaybackResult(
    PlaybackSource Source, IReadOnlyList<PlaybackEpisode> Episodes,
    IReadOnlyList<PlaybackPlaylist> Playlists, bool Failed = false, PlaybackPlaylist? LoadedPlaylist = null)
{
    internal ProviderAccessException? AccessFailure { get; init; }
}

public interface IPlaybackCatalog
{
    Task<bool> IsEnabledAsync();
    Task<IReadOnlyList<PlaybackSource>> GetSourcesAsync();
    Task<IReadOnlyList<BuiltInPlaybackSource>> GetBuiltInSourcesAsync();
    Task<bool> SaveBuiltInSourceAsync(string id, BuiltInPlaybackOptions options);
    Task<IReadOnlyList<PlaybackSourceCard>> GetSourceCardsAsync();
    Task<string?> GetDefaultSourceIdAsync();
    Task<bool> SetDefaultSourceAsync(string? id);
    Task SaveSourceOrderAsync(IReadOnlyList<string> ids);
    Task SetBuiltInHiddenAsync(string id, bool hidden);
    Task<AnimeFlowPreview> PreviewAnimeFlowAsync(CancellationToken ct);
    Task<int> ImportAnimeFlowAsync(IReadOnlyList<AnimeFlowDirectoryEntry> selected);
    Task<bool> SaveAnimeFlowSourceAsync(string key, CustomPlaybackSource source);
    Task RemoveAnimeFlowSourceAsync(string key);
    Task<IReadOnlyList<CustomPlaybackSource>> GetCustomSourcesAsync();
    Task SaveCustomSourcesAsync(IReadOnlyList<CustomPlaybackSource> sources);
    Task<IReadOnlyList<CustomPlaybackSource>> LoadSubscriptionAsync(string catalogId, CancellationToken ct);
    Task<bool> HasYouTubeKeyAsync();
    Task SaveYouTubeKeyAsync(string? key);
    Task<IReadOnlyList<PlaybackResult>> SearchAsync(IReadOnlyList<PlaybackSource> sources, string title, CancellationToken ct,
        IReadOnlyList<string>? knownAliases = null, int? libraryId = null, bool reuseRecent = false, bool allowBrowserRetry = true,
        bool forceRefresh = false, int? requiredEpisode = null);
    Task<PlaybackResult?> GetSavedEpisodesAsync(PlaybackSource source, int libraryId, string title,
        IReadOnlyList<string> aliases, bool freshOnly, CancellationToken ct);
    Task RememberPlaylistAsync(int libraryId, PlaybackSource source, PlaybackPlaylist playlist, CancellationToken ct,
        string? title = null, IReadOnlyList<string>? aliases = null, IReadOnlyList<PlaybackEpisode>? episodes = null);
    Task<IReadOnlyList<PlaybackEpisode>> GetPlaylistAsync(PlaybackSource source, PlaybackPlaylist playlist, CancellationToken ct);
    Task<Uri?> ResolveStreamAsync(PlaybackStream stream, CancellationToken ct, bool allowBrowserRetry = false, bool qualityProbe = false);
}

public sealed partial class PlaybackCatalog(
    IHttpClientFactory clients, ISettingsService settings, ISecureSettingsService secrets,
    ILogger<PlaybackCatalog>? logger = null, TimeProvider? timeProvider = null,
    IAnimeFlowDirectoryClient? animeFlowDirectory = null) : IPlaybackCatalog
{
    internal const string ClientName = "playback";
    private static readonly TimeSpan LookupTimeout = TimeSpan.FromSeconds(9);
    internal static readonly TimeSpan GirigiriSearchTimeout = TimeSpan.FromSeconds(38);
    private const int MaxAutomaticDetailsPerSource = 2;
    private static readonly TimeSpan EmptyLookupLifetime = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan SuccessfulLookupLifetime = TimeSpan.FromMinutes(5);
    private const string SourcesKey = "playback.customSources";
    private const string YouTubeKey = "playback.youtubeKey";
    private readonly object _lookupLock = new();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly XifanPlayback _xifanPlayback = new(clients);
    private readonly SemaphoreSlim _searchSlots = new(2, 2);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _sourceSearchSlots = new();
    private readonly SharedProviderOperation<(PlaybackSource, string, string, int?, int?, bool, string?), PlaybackResult> _searches = new();
    private readonly SharedProviderOperation<(PlaybackSource, string, bool), IReadOnlyList<PlaybackEpisode>> _playlists = new();
    private readonly SharedProviderOperation<(PlaybackSource, PlaybackStream, bool), Uri?> _resolutions = new();
    private readonly Dictionary<(PlaybackSource Source, string Title, string Aliases, int? LibraryId, int? Episode),
        (DateTimeOffset Expires, PlaybackResult Result)> _recentLookups = [];
    private sealed record AutomaticPlaylist(string Title, string Aliases, PlaybackPlaylist Playlist);

    private static readonly PlaybackSource[] BuiltInSources =
    [
        new("Xifan Anime Next", null, null, "https://next.xifanacg.com/", "Playback.Xifan", PlaybackProvider.Xifan, "https://api.xifanacg.com/"),
        new("girigiri", null, null, "https://bg.girigirilove.com/", "Playback.Girigiri", PlaybackProvider.Girigiri, "https://m3u8.girigirilove.com/"),
        new("Sakura Anime", null, null, "https://www.yinhuadm.xyz/vch/{title}.html", "Playback.Sakura", PlaybackProvider.Sakura),
        new("Sakura Anime (yhdm.one)", null, null, "https://yhdm.one/search?q={title}", "Playback.SakuraOne", PlaybackProvider.SakuraOne),
        new("Fengche Anime", null, null, "https://m.fcdm.org.cn/u/?wd={title}", "Playback.Fengche", PlaybackProvider.Fengche),
        new("Jibi Anime", null, null, "https://www.jibi.cc/index.php/vod/search.html?wd={title}", "Playback.Jibi", PlaybackProvider.Jibi),
        new("Senzhiwu Anime", null, null, "https://senfun.in/search.html?wd={title}", "Playback.Senzhiwu", PlaybackProvider.Senzhiwu),
        new("Fanqie Anime", null, null, "https://www.fqdm.cc/index.php/vod/search.html?wd={title}", "Playback.Fanqie", PlaybackProvider.Fanqie),
        new("Haixing Anime", null, null, "https://www.haixingdmx.com/s_all?ex=1&kw={title}", "Playback.Haixing", PlaybackProvider.Haixing),
        new("Qisefan", null, null, "https://www.7sefun.top/vodsearch/-------------.html?wd={title}", "Playback.Qisefan", PlaybackProvider.Qisefan),
        new("MuteFun", null, null, "https://www.mutefun.tv/vodsearch/-------------.html?wd={title}", "Playback.Mutefun", PlaybackProvider.Mutefun),
        new("Dida", null, null, "https://www.didahd.xyz/search/-------------.html?wd={title}&submit=", "Playback.Dida", PlaybackProvider.Dida),
        new("AGE Anime", null, null, "https://www.age.tv/", "Playback.Age"),
        new("Bahamut Anime Crazy", null, null, "https://ani.gamer.com.tw/search.php?keyword={title}", "Playback.Bahamut"),
        new("Jocy", null, null, "https://jcyapp.cn/", "Playback.Jocy"),
        new("OmoFun", null, null, "https://www.omofuna.com/search/{title}-------------.html", "Playback.OmoFun"),
        new("Jiandan Anime", null, null, "https://www.jiandandm.com/search/{title}-------------.html", "Playback.Jiandan"),
        new("Bilibili", null, null, "https://www.bilibili.com/anime/", "Playback.Bilibili"),
        new("Muse Asia", "UCGbshtvS9t-8CW11W7TooQg", null),
        new("Ani-One Asia", "UC0wNSTMWIL3qaorLx0jie6A", null),
        new("Mengdao Anime", null, null, "https://www.gpjda.com/", "Playback.Mengdao"),
        new("Anime KIKU", null, null, "https://www.dmmiku.com/", "Playback.Kiku"),
        new("Anime Bus", null, null, "https://dmbus.cc/", "Playback.AnimeBus"),
        new("MX Anime", null, null, "https://www.dcc3.com/", "Playback.MxAnime"),
        new("Moonci", null, null, "https://www.moonci.com/", "Playback.Moonci"),
        new("akianime", null, null, "https://www.akianime.cc/", "Playback.AkiAnime"),
        new("anime7", null, null, "https://anime7.top/", "Playback.AnimeSeven"),
        new("Orange Anime", null, null, "https://www.mgnacg.com/", "Playback.OrangeAnime"),
        new("Lumanman Anime", null, null, "https://www.lmm21.com/", "Playback.LmmAnime"),
        new("Huazi Anime", null, null, "https://www.huazidm.com/", "Playback.HuaziAnime"),
        new("Anime Republic (dmghg1)", null, null, "https://dmghg1.com/", "Playback.AnimeRepublicDirectory"),
    ];

    public Task<bool> IsEnabledAsync()
        => settings.GetBoolAsync(SettingKeys.OnlineWatchEnabled, SettingKeys.DefaultOnlineWatchEnabled);

    public async Task<IReadOnlyList<PlaybackSource>> GetSourcesAsync()
        => (await GetSourceCardsAsync()).Where(card => card.Enabled).Select(card => card.Source).ToArray();

    public async Task<IReadOnlyList<CustomPlaybackSource>> GetCustomSourcesAsync()
    {
        var json = await settings.GetAsync(SourcesKey);
        if (json is null)
        {
            return [];
        }

        try
        {
            return AssignCustomIds((JsonSerializer.Deserialize<CustomPlaybackSource[]>(json) ?? [])
                .Where(s => s is not null && IsValidSource(s)).Take(MaxCustomSources));
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static bool IsValidSource(CustomPlaybackSource source)
    {
        const string marker = "anivault-title-placeholder";
        return !string.IsNullOrWhiteSpace(source.Name) && source.Name.Length <= 80
            && source.UrlTemplate is { Length: <= 2048 } template
            && TryHttpsUrl(template.Replace("{title}", marker, StringComparison.Ordinal)) is { } uri
            && uri.Fragment.Length == 0
            && !uri.Host.Contains(marker, StringComparison.OrdinalIgnoreCase)
            && (uri.PathAndQuery.Contains(marker, StringComparison.Ordinal)
                || (source.BrowserOnly && !template.Contains("{title}", StringComparison.Ordinal)));
    }

    public static Uri? TryHttpsUrl(string? value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
           && uri.Host.Length != 0 && uri.UserInfo.Length == 0 ? uri : null;

    public static bool IsDirectMedia(Uri uri)
        => uri.IsAbsoluteUri && TryHttpsUrl(uri.OriginalString) is not null
           && Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() is ".mp4" or ".m3u8" or ".webm" or ".mkv";

    public Task SaveCustomSourcesAsync(IReadOnlyList<CustomPlaybackSource> sources)
    {
        if (sources.Count > MaxCustomSources || sources.Any(s => !IsValidSource(s)))
        {
            throw new ArgumentException("Invalid playback sources.", nameof(sources));
        }

        return settings.SetAsync(SourcesKey, JsonSerializer.Serialize(AssignCustomIds(sources)));
    }

    public async Task<bool> HasYouTubeKeyAsync() => !string.IsNullOrWhiteSpace(await secrets.GetAsync(YouTubeKey));

    public Task SaveYouTubeKeyAsync(string? key) => secrets.SetAsync(YouTubeKey, key);

    public static bool IsValidYouTubeKey(string key)
        => key is { Length: > 0 and <= 256 } && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    public async Task<IReadOnlyList<PlaybackResult>> SearchAsync(
        IReadOnlyList<PlaybackSource> sources, string title, CancellationToken ct, IReadOnlyList<string>? knownAliases = null,
        int? libraryId = null, bool reuseRecent = false, bool allowBrowserRetry = true, bool forceRefresh = false,
        int? requiredEpisode = null)
    {
        if (!await IsEnabledAsync() || string.IsNullOrWhiteSpace(title) || title.Length > 250)
        {
            return [];
        }

        var key = sources.Any(s => s.ChannelId is not null) ? await secrets.GetAsync(YouTubeKey, ct) : null;
        return await Task.WhenAll(sources.Select(s => SearchSourceAsync(s, title.Trim(), key, knownAliases ?? [],
            libraryId, reuseRecent && s.ChannelId is null, allowBrowserRetry, forceRefresh, requiredEpisode, ct)));
    }

    public async Task<IReadOnlyList<PlaybackEpisode>> GetPlaylistAsync(PlaybackSource source, PlaybackPlaylist playlist, CancellationToken ct)
    {
        if (!await IsEnabledAsync())
        {
            return [];
        }

        return await FetchPlaylistAsync(source, playlist, ct, allowBrowserRetry: true);
    }

    private Task<IReadOnlyList<PlaybackEpisode>> FetchPlaylistAsync(PlaybackSource source, PlaybackPlaylist playlist,
        CancellationToken ct, bool allowBrowserRetry)
        => _playlists.RunAsync((source, playlist.Id, allowBrowserRetry), async token =>
        {
            using var operation = ProviderRequestPolicy.Begin(RequestScope(source), ProviderStage.Episodes, allowBrowserRetry);
            var started = Stopwatch.GetTimestamp();
            try
            {
                var episodes = await GetPlaylistCoreAsync(source, playlist, token).ConfigureAwait(false);
                LogProviderStage("Episodes", source, started, episodes.Count > 0 ? "Success" : "Empty");
                return episodes;
            }
            catch (Exception ex)
            {
                LogProviderStage("Episodes", source, started, DescribeFailure(ex));
                throw;
            }
        }, ct);

    private async Task<IReadOnlyList<PlaybackEpisode>> GetPlaylistCoreAsync(PlaybackSource source, PlaybackPlaylist playlist, CancellationToken ct)
    {
        using var client = clients.CreateClient(ClientName);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(LookupTimeout);
        var token = deadline.Token;
        return source.Provider switch
        {
            PlaybackProvider.Xifan => await XifanPlayback.GetEpisodesAsync(client, source, playlist.Id, token),
            PlaybackProvider.Girigiri => await GirigiriPlayback.GetEpisodesAsync(client, source, playlist.Id, token),
            _ when WebsiteEpisodes.Supports(source.Provider)
                => await WebsiteEpisodes.GetEpisodesAsync(client, source, playlist.Id, token),
            _ when source.ChannelId is not null && await secrets.GetAsync(YouTubeKey, token) is { } key && IsValidYouTubeKey(key)
                => await YouTubePlayback.GetEpisodesAsync(client, playlist.Id, key, token),
            _ => [],
        };
    }

    public async Task<Uri?> ResolveStreamAsync(PlaybackStream stream, CancellationToken ct,
        bool allowBrowserRetry = false, bool qualityProbe = false)
    {
        if (!await settings.GetBoolAsync(SettingKeys.OnlineWatchEnabled, SettingKeys.DefaultOnlineWatchEnabled, ct)
            || TryHttpsUrl(stream.Url.OriginalString) is not { } address)
        {
            return null;
        }

        if (stream.Provider == PlaybackProvider.None)
        {
            return address;
        }

        if (BuiltInSources.FirstOrDefault(source => source.Provider == stream.Provider) is not { } original)
        {
            return null;
        }

        var overrides = await ReadBuiltInOptionsAsync(ct);
        var configured = ApplyBuiltInOptions(original, overrides.GetValueOrDefault(SourceId(original)));
        if (!configured.Enabled || configured.Current.WebsiteOrigin is not { } site
            || Uri.Compare(site, address, UriComponents.SchemeAndServer, UriFormat.UriEscaped, StringComparison.OrdinalIgnoreCase) != 0)
        {
            return null;
        }

        var source = configured.Current;
        // Share the in-flight address across display metadata, preserving the actual route and retry permission.
        var requestStream = stream.Provider == PlaybackProvider.Xifan
            ? stream with { Height = null }
            : stream with { Height = null, Name = null, ProviderEpisodeId = null };
        return await _resolutions.RunAsync((source, requestStream, allowBrowserRetry), async token =>
        {
            using var operation = ProviderRequestPolicy.Begin(RequestScope(source),
                qualityProbe ? ProviderStage.QualityProbe : ProviderStage.StreamAddress, allowBrowserRetry);
            using var client = clients.CreateClient(ClientName);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(LookupTimeout);
            // Line names are part of ticket selection even when the provider episode ID is shared.
            return stream.Provider switch
            {
                PlaybackProvider.Xifan => await _xifanPlayback.ResolveAsync(source, requestStream, allowBrowserRetry, deadline.Token),
                PlaybackProvider.Girigiri => await GirigiriPlayback.ResolveAsync(client, address, deadline.Token),
                _ when WebsiteEpisodes.HasDirectLines(stream.Provider) =>
                    await WebsiteEpisodes.ResolveAsync(client, source, address, deadline.Token),
                _ => null,
            };
        }, ct);
    }

    private async Task<PlaybackResult> SearchSourceAsync(
        PlaybackSource source, string title, string? key, IReadOnlyList<string> knownAliases,
        int? libraryId, bool reuseRecent, bool allowBrowserRetry, bool forceRefresh, int? requiredEpisode, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var cacheKey = (source, title, string.Join('\n', knownAliases), libraryId, requiredEpisode);
        if (reuseRecent && !forceRefresh)
        {
            lock (_lookupLock)
            {
                if (_recentLookups.TryGetValue(cacheKey, out var cached) && cached.Expires > _time.GetUtcNow())
                {
                    return cached.Result;
                }
            }
            if (libraryId is > 0 && SupportsSavedEpisodes(source)
                && await GetSavedEpisodesAsync(source, libraryId.Value, title, knownAliases, freshOnly: true, ct) is { } saved
                && (requiredEpisode is null || HasConfirmedEpisode(saved.Episodes, requiredEpisode)))
            {
                return saved;
            }
        }

        var started = Stopwatch.GetTimestamp();
        try
        {
            var result = await _searches.RunAsync((source, title, cacheKey.Item3, libraryId, requiredEpisode, allowBrowserRetry, key),
                async token =>
                {
                    var scope = RequestScope(source);
                    var sourceSlot = _sourceSearchSlots.GetOrAdd(scope, static _ => new SemaphoreSlim(1, 1));
                    // Queued jobs for one source must leave room for another source.
                    await sourceSlot.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        await _searchSlots.WaitAsync(token).ConfigureAwait(false);
                        try
                        {
                            using var client = clients.CreateClient(ClientName);
                            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                            deadline.CancelAfter(source.Provider == PlaybackProvider.Girigiri ? GirigiriSearchTimeout : LookupTimeout);
                            using var operation = ProviderRequestPolicy.Begin(scope, ProviderStage.Search, allowBrowserRetry);
                            return await SearchWithRememberedPlaylistAsync(client, source, title, key, knownAliases,
                                libraryId, allowBrowserRetry, requiredEpisode, deadline.Token)
                                .WaitAsync(deadline.Token).ConfigureAwait(false);
                        }
                        finally { _searchSlots.Release(); }
                    }
                    finally { sourceSlot.Release(); }
                }, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var hasEpisodes = result.Episodes.Count > 0;
            var isEmpty = !hasEpisodes && result.Playlists.Count == 0 && !result.Failed && result.AccessFailure is null;
            if (reuseRecent && !source.IsBrowserOnly && (isEmpty || hasEpisodes && source.UrlTemplate is null))
            {
                var lifetime = isEmpty ? EmptyLookupLifetime : SuccessfulLookupLifetime;
                lock (_lookupLock)
                {
                    if (_recentLookups.Count >= 128 && !_recentLookups.ContainsKey(cacheKey))
                    {
                        _recentLookups.Remove(_recentLookups.MinBy(entry => entry.Value.Expires).Key);
                    }
                    _recentLookups[cacheKey] = (_time.GetUtcNow().Add(lifetime), result);
                }
            }
            LogProviderStage("Search", source, started, result.Episodes.Count > 0 || result.Playlists.Count > 0 ? "Success" : "Empty");
            return result;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LogProviderStage("Search", source, started, DescribeFailure(ex));
            return new PlaybackResult(source, [], [], Failed: true) { AccessFailure = ex as ProviderAccessException };
        }
    }

    private static string RequestScope(PlaybackSource source)
    {
        var url = source.ApiOrigin ?? source.WebsiteOrigin?.AbsoluteUri ?? source.UrlTemplate;
        return $"playback:{source.Provider}:{TryHttpsUrl(url)?.Authority ?? source.ChannelId ?? source.Name}";
    }

    private static string DescribeFailure(Exception ex) => ex switch
    {
        OperationCanceledException => "TimeoutOrCanceled",
        HttpRequestException { StatusCode: { } status } => FormattableString.Invariant($"HTTP {(int)status}"),
        _ => ex.GetType().Name,
    };

    private void LogProviderStage(string stage, PlaybackSource source, long started, string outcome)
        => logger?.LogInformation("Playback {Stage} {Source} {Outcome} in {ElapsedMs:F0} ms.",
            stage, source.Name, outcome, Stopwatch.GetElapsedTime(started).TotalMilliseconds);

    public async Task RememberPlaylistAsync(int libraryId, PlaybackSource source, PlaybackPlaylist playlist, CancellationToken ct,
        string? title = null, IReadOnlyList<string>? aliases = null, IReadOnlyList<PlaybackEpisode>? episodes = null)
    {
        var key = PlaylistKey(libraryId, source);
        await settings.SetAsync(key, JsonSerializer.Serialize(playlist), ct);
        if (title is not null && episodes is not null)
        {
            await SaveEpisodePagesAsync(new(source, episodes, [playlist], LoadedPlaylist: playlist),
                key, title, string.Join('\n', aliases ?? []), ct);
        }
        lock (_lookupLock)
        {
            foreach (var lookup in _recentLookups.Keys.Where(key => key.LibraryId == libraryId && key.Source == source).ToArray())
            {
                _recentLookups.Remove(lookup);
            }
        }
    }

    private static string PlaylistKey(int libraryId, PlaybackSource source)
    {
        var identity = $"{source.Provider}\n{source.ChannelId}\n{source.BrowserTemplate}\n{source.ApiOrigin}";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return FormattableString.Invariant($"playback.playlist.{libraryId}.{hash}");
    }

    private async Task<PlaybackResult> SearchWithRememberedPlaylistAsync(HttpClient client, PlaybackSource source, string title,
        string? key, IReadOnlyList<string> aliases, int? libraryId, bool allowBrowserRetry, int? requiredEpisode,
        CancellationToken ct)
    {
        // Remembered and newly discovered playlists spend the same detail budget.
        var attemptedPlaylists = new HashSet<string>(StringComparer.Ordinal);
        async Task<IReadOnlyList<PlaybackEpisode>> LoadDetailsAsync(PlaybackPlaylist playlist, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (attemptedPlaylists.Count >= MaxAutomaticDetailsPerSource || !attemptedPlaylists.Add(playlist.Id))
            {
                return [];
            }

            try
            {
                return await FetchPlaylistAsync(source, playlist, token, allowBrowserRetry).ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                return [];
            }
        }

        if (libraryId is not { } id || source.Provider == PlaybackProvider.None && source.ChannelId is null)
        {
            return await SearchSourceCoreAsync(client, source, title, key, aliases, LoadDetailsAsync, ct, requiredEpisode);
        }

        var manualKey = PlaylistKey(id, source);
        var manual = DeserializeRemembered<PlaybackPlaylist>(await settings.GetAsync(manualKey, ct));
        var aliasKey = string.Join('\n', aliases);
        if (manual is { Id.Length: > 0 } && await LoadDetailsAsync(manual, ct) is { Count: > 0 } manualEpisodes)
        {
            var userChoice = new PlaybackResult(source, manualEpisodes, [manual], LoadedPlaylist: manual);
            await SaveEpisodePagesAsync(userChoice, manualKey, title, aliasKey, ct);
            return userChoice;
        }

        // Store automatic matches separately so an automatic search never replaces a user choice.
        var autoKey = manualKey + ".automatic";
        var stored = source.Provider == PlaybackProvider.None ? null
            : DeserializeRemembered<AutomaticPlaylist>(await settings.GetAsync(autoKey, ct));
        var automatic = stored is { Playlist.Id.Length: > 0 } && stored.Title == title && stored.Aliases == aliasKey
            ? stored.Playlist : null;
        if (requiredEpisode is null && automatic is not null
            && PlaybackTitleSearch.RankMatches(title, aliases, [automatic]).Any()
            && await LoadDetailsAsync(automatic, ct) is { } savedEpisodes && HasConfirmedEpisode(savedEpisodes, null))
        {
            var savedChoice = new PlaybackResult(source, savedEpisodes, [automatic], LoadedPlaylist: automatic);
            await SaveEpisodePagesAsync(savedChoice, manualKey, title, aliasKey, ct);
            return savedChoice;
        }

        var result = await SearchSourceCoreAsync(client, source, title, key, aliases, LoadDetailsAsync, ct, requiredEpisode);
        if (source.Provider != PlaybackProvider.None && result.Episodes.Count > 0 && result.LoadedPlaylist is { } matched)
        {
            await SaveAutomaticPlaylistAsync(autoKey, new(title, aliasKey, matched), ct);
            await SaveEpisodePagesAsync(result, manualKey, title, aliasKey, ct);
        }
        else if (automatic is not null && requiredEpisode is null)
        {
            await SaveAutomaticPlaylistAsync(autoKey, null, ct);
        }
        return result;
    }

    private async Task SaveAutomaticPlaylistAsync(string setting, AutomaticPlaylist? playlist, CancellationToken ct)
    {
        try
        {
            await settings.SetAsync(setting, playlist is null ? null : JsonSerializer.Serialize(playlist), ct);
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteException)
        {
            logger?.LogWarning(ex, "Could not save the automatic playback match.");
        }
    }

    private static T? DeserializeRemembered<T>(string? json) where T : class
    {
        try { return json is null ? null : JsonSerializer.Deserialize<T>(json); }
        catch (JsonException) { return null; }
    }

    private static async Task<PlaybackResult> SearchSourceCoreAsync(
        HttpClient client, PlaybackSource source, string title, string? key, IReadOnlyList<string> knownAliases,
        Func<PlaybackPlaylist, CancellationToken, Task<IReadOnlyList<PlaybackEpisode>>> loadDetails,
        CancellationToken token, int? requiredEpisode)
    {
        if (source.Provider == PlaybackProvider.Xifan)
        {
            return await XifanPlayback.SearchAsync(client, source, title, knownAliases, loadDetails, token, requiredEpisode);
        }

        if (source.Provider == PlaybackProvider.Girigiri)
        {
            return await GirigiriPlayback.SearchAsync(client, source, title, knownAliases, loadDetails, token, requiredEpisode);
        }

        if (WebsiteEpisodes.Supports(source.Provider))
        {
            return await WebsiteEpisodes.SearchAsync(client, source, title, knownAliases, loadDetails, token, requiredEpisode);
        }

        if (source.UrlTemplate is { } template &&
            TryHttpsUrl(template.Replace("{title}", Uri.EscapeDataString(title), StringComparison.Ordinal)) is { } endpoint)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            using var document = await ReadJsonAsync(client, request, token);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("episodes", out var array) || array.ValueKind != JsonValueKind.Array)
            {
                throw new JsonException("Playback source must return an episodes array.");
            }

            var episodes = array.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.Object)
                .Select(ReadEpisode)
                .OfType<PlaybackEpisode>()
                .DistinctBy(item => item.Url)
                .Take(150)
                .OrderBy(item => item.Number ?? int.MaxValue)
                .ToArray();
            return new PlaybackResult(source, episodes, []);
        }

        return source.ChannelId is not null && key is not null && IsValidYouTubeKey(key)
            ? await YouTubePlayback.SearchAsync(client, source, title, key, token)
            : new PlaybackResult(source, [], []);
    }

    private static PlaybackEpisode? ReadEpisode(JsonElement item)
    {
        if (StringProperty(item, "title") is not { Length: > 0 } title)
        {
            return null;
        }

        var url = TryHttpsUrl(StringProperty(item, "url"));
        var number = item.TryGetProperty("number", out var value) && value.ValueKind == JsonValueKind.Number
                     && value.TryGetInt32(out var n) && n > 0 ? (int?)n : null;
        var streams = item.TryGetProperty("streams", out var array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray()
                .Select(line => (Url: TryHttpsUrl(StringProperty(line, "url")), Name: StringProperty(line, "name"),
                    Height: PositiveNumber(line, "height")))
                .Where(line => line.Url is not null)
                .DistinctBy(line => line.Url)
                .Take(12)
                .Select(line => new PlaybackStream(line.Url!, line.Name, Height: line.Height))
                .ToArray()
            : [];

        return (url ?? streams.FirstOrDefault()?.Url) is { } target
            ? new PlaybackEpisode(title, target, number, streams.Length > 0 ? streams
                : IsDirectMedia(target) && PositiveNumber(item, "height") is { } height ? [new(target, Height: height)] : null)
            : null;
    }

    internal static string? StringProperty(JsonElement item, string name)
        => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var field)
           && field.ValueKind == JsonValueKind.String ? field.GetString()?.Trim() : null;

    internal static IEnumerable<JsonElement> ArrayItems(JsonElement item, string name)
        => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.Array
            ? field.EnumerateArray() : [];

    internal static int? PositiveNumber(JsonElement item, string name)
        => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var field)
           && field.ValueKind == JsonValueKind.Number && field.TryGetDecimal(out var value)
           && value is >= 1 and <= int.MaxValue && value == decimal.Truncate(value) ? (int)value : null;

    internal static async Task<PlaybackResult> LoadExactMatchAsync(PlaybackSource source, string title, IReadOnlyList<string> knownAliases,
        IReadOnlyList<PlaybackPlaylist> matches, Func<PlaybackPlaylist, CancellationToken, Task<IReadOnlyList<PlaybackEpisode>>> load,
        CancellationToken ct, int? requiredEpisode)
    {
        var ranks = PlaybackTitleSearch.RankMatches(title, knownAliases, matches)
            .GroupBy(match => match.Rank).OrderBy(group => group.Key).Take(2);
        foreach (var rank in ranks)
        {
            ct.ThrowIfCancellationRequested();
            // Equal-confidence editions can share episode numbers. Ask the user to choose.
            if (rank.Take(2).ToArray() is not [{ Playlist: var candidate }])
            {
                break;
            }
            var episodes = await load(candidate, ct);
            ct.ThrowIfCancellationRequested();
            if (HasConfirmedEpisode(episodes, requiredEpisode))
            {
                return new PlaybackResult(source, episodes, matches, LoadedPlaylist: candidate);
            }
        }

        return new PlaybackResult(source, [], matches);
    }

    private static bool HasConfirmedEpisode(IReadOnlyList<PlaybackEpisode> episodes, int? requiredEpisode)
        => episodes.Where(episode => episode.Number is > 0 && (requiredEpisode is null || episode.Number == requiredEpisode))
            .GroupBy(episode => episode.Number).Any(group => group.Count() == 1);

    internal static async Task<JsonDocument> ReadJsonAsync(HttpClient client, HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await client.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
    }
}
