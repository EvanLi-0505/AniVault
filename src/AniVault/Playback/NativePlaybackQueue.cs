namespace AniVault.Playback;

public sealed record NativePlaybackLine(string SourceName, PlaybackStream Stream)
{
    public string Label => string.IsNullOrWhiteSpace(Stream.Name) ? SourceName : $"{SourceName} · {Stream.Name}";
    public string ChoiceLabel => string.IsNullOrWhiteSpace(Stream.Name) ? SourceName : Stream.Name;
    public override string ToString() => ChoiceLabel;
}

public sealed record NativePlaybackEntry(PlaybackEpisode Episode, IReadOnlyList<NativePlaybackLine> Lines, string? ResolvedTitle = null)
{
    public string DisplayTitle => ResolvedTitle ?? Episode.Title;
    public override string ToString() => DisplayTitle;
}
public sealed record NativePlaybackQueue(string Title, IReadOnlyList<NativePlaybackEntry> Entries, bool IsOffline = false);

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
        IReadOnlyList<PlaybackResult> results, bool includeOtherEpisodes = false)
    {
        var entries = new List<NativePlaybackEntry>();
        foreach (var episode in episodes)
        {
            var lines = new List<NativePlaybackLine>();
            lines.AddRange(episode.NativeStreams.Select(s => new NativePlaybackLine(source.Name, s)));

            // Only equate episodes by unambiguous numbers. Titles and list positions can differ
            // for recaps, specials, translations, and alternate season numbering.
            if (episode.Number is { } number && episodes.Count(e => e.Number == number) == 1)
            {
                foreach (var result in results.Where(r => r.Source != source))
                {
                    var candidates = result.Episodes.Where(e => e.Number == number).Take(2).ToArray();
                    if (candidates.Length == 1)
                    {
                        lines.AddRange(candidates[0].NativeStreams.Select(s => new NativePlaybackLine(result.Source.Name, s)));
                    }
                }
            }

            entries.Add(new NativePlaybackEntry(episode, lines.DistinctBy(line =>
                (line.Stream.Url, line.Stream.Provider == PlaybackProvider.None ? null : line.Stream.Name)).ToArray()));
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

    public static bool CanResume(long time, long previousLength, long newLength)
        => time > 0 && previousLength > 0 && newLength > time
           && Math.Abs(previousLength - newLength) <= Math.Max(5_000, previousLength / 20);
}
