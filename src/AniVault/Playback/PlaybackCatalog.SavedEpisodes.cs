using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AniVault.Playback;

public sealed partial class PlaybackCatalog
{
    private static readonly TimeSpan SavedEpisodeLifetime = TimeSpan.FromMinutes(30);
    private sealed record SavedEpisodeList(string Title, string Aliases, DateTimeOffset CheckedAt,
        PlaybackPlaylist Playlist, IReadOnlyList<PlaybackEpisode> Episodes);

    private static bool SupportsSavedEpisodes(PlaybackSource source)
        => source.Provider is PlaybackProvider.Xifan or PlaybackProvider.Girigiri || WebsiteEpisodes.Supports(source.Provider);

    public async Task<PlaybackResult?> GetSavedEpisodesAsync(PlaybackSource source, int libraryId, string title,
        IReadOnlyList<string> aliases, bool freshOnly, CancellationToken ct)
    {
        if (libraryId <= 0 || !SupportsSavedEpisodes(source) || !await IsEnabledAsync())
        {
            return null;
        }

        try
        {
            var key = PlaylistKey(libraryId, source);
            var manual = DeserializeRemembered<PlaybackPlaylist>(await settings.GetAsync(key, ct));
            return await ReadSavedEpisodesAsync(source, key, title, aliases, manual?.Id, freshOnly, ct);
        }
        catch (SqliteException)
        {
            return null;
        }
    }

    private async Task<PlaybackResult?> ReadSavedEpisodesAsync(PlaybackSource source, string key, string title,
        IReadOnlyList<string> aliases, string? manualId, bool freshOnly, CancellationToken ct)
    {
        try
        {
            var saved = DeserializeRemembered<SavedEpisodeList>(await settings.GetAsync(key + ".episodePages", ct));
            if (saved is not { Playlist.Id.Length: > 0, Episodes.Count: > 0 and <= 150 }
                || saved.Title != title || saved.Aliases != string.Join('\n', aliases)
                || (manualId is not null ? saved.Playlist.Id != manualId
                    : !PlaybackTitleSearch.RankMatches(title, aliases, [saved.Playlist]).Any())
                || freshOnly && _time.GetUtcNow() - saved.CheckedAt >= SavedEpisodeLifetime
                || !HasStableEpisodePages(source, saved.Episodes))
            {
                return null;
            }

            return new(source, saved.Episodes, [saved.Playlist], LoadedPlaylist: saved.Playlist);
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteException)
        {
            logger?.LogWarning("Could not read saved episode pages: {Failure}", ex.GetType().Name);
            return null;
        }
    }

    private async Task SaveEpisodePagesAsync(PlaybackResult result, string key, string title, string aliases,
        CancellationToken ct)
    {
        if (!SupportsSavedEpisodes(result.Source) || result.LoadedPlaylist is not { } playlist
            || result.Episodes.Count == 0 || !HasStableEpisodePages(result.Source, result.Episodes))
        {
            return;
        }

        try
        {
            var saved = new SavedEpisodeList(title, aliases, _time.GetUtcNow(), playlist, result.Episodes);
            await settings.SetAsync(key + ".episodePages", JsonSerializer.Serialize(saved), ct);
        }
        catch (Exception ex) when (ex is DbUpdateException or SqliteException)
        {
            logger?.LogWarning("Could not save episode pages: {Failure}", ex.GetType().Name);
        }
    }

    private static bool HasStableEpisodePages(PlaybackSource source, IReadOnlyList<PlaybackEpisode> episodes)
    {
        if (source.WebsiteOrigin is not { } site)
        {
            return false;
        }

        bool IsPage(Uri? address) => address is { IsAbsoluteUri: true, Query.Length: 0, Fragment.Length: 0 }
            && TryHttpsUrl(address.OriginalString) is not null && !IsDirectMedia(address)
            && Uri.Compare(site, address, UriComponents.SchemeAndServer, UriFormat.UriEscaped,
                StringComparison.OrdinalIgnoreCase) == 0;

        return episodes.All(episode => episode is { Number: > 0, Streams.Count: <= 12 } && IsPage(episode.Url)
            && episode.Streams.All(stream => stream is not null && stream.Provider == source.Provider && IsPage(stream.Url)));
    }
}
