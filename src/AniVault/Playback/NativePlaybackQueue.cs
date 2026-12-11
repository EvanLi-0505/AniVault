using System.Net;

namespace AniVault.Playback;

public sealed record NativePlaybackLine(string SourceName, PlaybackStream Stream)
{
    public PlaybackSource? Source { get; init; }
    public string Label => string.IsNullOrWhiteSpace(Stream.Name) ? SourceName : $"{SourceName} · {Stream.Name}";
    public string ChoiceLabel => string.IsNullOrWhiteSpace(Stream.Name) ? SourceName : Stream.Name;
    public override string ToString() => ChoiceLabel;
}

public enum PlaybackPresetState { NotLoaded, NeedsConfirmation, NoEpisode, Failed, Browser }

public sealed record PlaybackPresetInfo(string SourceName, PlaybackPresetState State, Uri? Website = null)
{
    internal PlaybackSource? Source { get; init; }
}

public sealed record NativePlaybackEntry(PlaybackEpisode Episode, IReadOnlyList<NativePlaybackLine> Lines, string? ResolvedTitle = null)
{
    public IReadOnlyList<PlaybackPresetInfo> Presets { get; init; } = [];
    public string DisplayTitle => ResolvedTitle ?? Episode.Title;
    public override string ToString() => DisplayTitle;
}
public sealed record NativePlaybackQueue(string Title, IReadOnlyList<NativePlaybackEntry> Entries, bool IsOffline = false)
{
    internal IReadOnlyList<string> LookupAliases { get; init; } = [];
    internal int? LibraryId { get; init; }
    internal int? DownloadEntryIndex { get; init; }
}

public static class NativePlaybackQueues
{
    public static NativePlaybackQueue FromOffline(string title, string sourceName, IReadOnlyList<OfflineEpisode> episodes)
    {
        var entries = episodes.Select(item =>
        {
            var address = new Uri(item.Path);
            var episode = new PlaybackEpisode(item.Title, address, item.Number);
            return new NativePlaybackEntry(episode, [new(sourceName, new(address))]);
        }).ToArray();
        return new NativePlaybackQueue(title, entries, IsOffline: true);
    }

    public static NativePlaybackQueue Create(
        string title, PlaybackSource source, IReadOnlyList<PlaybackEpisode> episodes,
        IReadOnlyList<PlaybackResult> results, bool includeOtherEpisodes = false, IReadOnlyList<PlaybackSource>? presets = null)
    {
        var entries = new List<NativePlaybackEntry>();
        foreach (var episode in episodes)
        {
            var lines = new List<NativePlaybackLine>();
            lines.AddRange(episode.NativeStreams.Select(s => new NativePlaybackLine(source.Name, s) { Source = source }));

            // Only equate episodes by unambiguous numbers. Titles and list positions can differ
            // for recaps, specials, translations, and alternate season numbering.
            var matchingNumber = episode.Number is { } number && episodes.Count(e => e.Number == number) == 1
                ? (int?)number : null;
            if (matchingNumber is { } matched)
            {
                foreach (var result in results.Where(r => r.Source != source))
                {
                    var candidates = result.Episodes.Where(e => e.Number == matched).Take(2).ToArray();
                    if (candidates.Length == 1)
                    {
                        lines.AddRange(candidates[0].NativeStreams.Select(s => new NativePlaybackLine(result.Source.Name, s)
                        {
                            Source = result.Source,
                        }));
                    }
                }
            }

            var distinctLines = lines.DistinctBy(line => (line.Stream.Url,
                line.Stream.Provider == PlaybackProvider.None ? null : line.Stream.Name,
                line.Source?.IsPreset == true ? line.Source : null)).ToArray();
            entries.Add(new NativePlaybackEntry(episode, distinctLines)
            {
                Presets = presets?.Where(preset => distinctLines.All(line => line.Source != preset))
                    .Select(preset => DescribePreset(preset, results.FirstOrDefault(result => result.Source == preset), matchingNumber, title))
                    .ToArray() ?? [],
            });
        }

        if (includeOtherEpisodes && episodes.All(episode => episode.Number is > 0))
        {
            var present = entries.Select(entry => entry.Episode.Number!.Value).ToHashSet();
            foreach (var result in results.Where(result => result.Source != source))
            {
                foreach (var group in result.Episodes.Where(episode => episode.Number is > 0 && episode.CanPlayInApp)
                             .GroupBy(episode => episode.Number!.Value))
                {
                    if (entries.Count >= 150)
                    {
                        break;
                    }

                    var candidates = group.Take(2).ToArray();
                    if (candidates.Length == 1 && present.Add(group.Key))
                    {
                        var candidate = candidates[0];
                        entries.Add(new NativePlaybackEntry(candidate,
                            candidate.NativeStreams.Select(stream => new NativePlaybackLine(result.Source.Name, stream)).ToArray()));
                    }
                }
            }
            return new NativePlaybackQueue(title, entries.OrderBy(entry => entry.Episode.Number).ToArray());
        }

        return new NativePlaybackQueue(title, entries);
    }

    internal static NativePlaybackEntry WithLoadedSources(NativePlaybackQueue queue, NativePlaybackEntry entry,
        IReadOnlyDictionary<PlaybackSource, PlaybackResult> results)
    {
        if (entry.Episode.Number is not { } number || queue.Entries.Count(candidate => candidate.Episode.Number == number) != 1)
        {
            return entry;
        }

        var lines = entry.Lines.ToList();
        var presets = new List<PlaybackPresetInfo>();
        foreach (var preset in entry.Presets)
        {
            if (preset.Source is not { } source || !results.TryGetValue(source, out var result))
            {
                presets.Add(preset);
                continue;
            }
            if (result.Episodes.Where(episode => episode.Number == number).Take(2).ToArray() is [{ CanPlayInApp: true } match])
            {
                lines.AddRange(match.NativeStreams.Select(stream => new NativePlaybackLine(source.Name, stream) { Source = source }));
            }
            else
            {
                presets.Add(DescribePreset(source, result, number, queue.Title));
            }
        }
        return entry with { Lines = lines, Presets = presets };
    }

    private static PlaybackPresetInfo DescribePreset(PlaybackSource source, PlaybackResult? result, int? number, string title)
    {
        if (number is not null
            && result?.Episodes.Where(episode => episode.Number == number).Take(2).ToArray() is [{ CanPlayInApp: false } episode])
        {
            return new(source.Name, PlaybackPresetState.Browser, episode.Url);
        }

        if ((source.IsBrowserOnly || result?.AccessFailure?.StatusCode == HttpStatusCode.Forbidden)
            && source.BuildBrowserLink(title) is { } website)
        {
            return new(source.Name, PlaybackPresetState.Browser, website);
        }

        return new(source.Name, result switch
        {
            null => PlaybackPresetState.NotLoaded,
            { Failed: true } => PlaybackPresetState.Failed,
            { Episodes.Count: 0, Playlists.Count: > 0, LoadedPlaylist: null } => PlaybackPresetState.NeedsConfirmation,
            _ => PlaybackPresetState.NoEpisode,
        }) { Source = number is not null ? source : null };
    }

    public static bool CanResume(long time, long previousLength, long newLength)
        => time > 0 && previousLength > 0 && newLength > time
           && Math.Abs(previousLength - newLength) <= Math.Max(5_000, previousLength / 20);
}
