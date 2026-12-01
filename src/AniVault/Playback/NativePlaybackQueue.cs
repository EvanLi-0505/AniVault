namespace AniVault.Playback;

public sealed record NativePlaybackLine(string SourceName, PlaybackStream Stream)
{
    public string Label => string.IsNullOrWhiteSpace(Stream.Name) ? SourceName : $"{SourceName} · {Stream.Name}";
    public string ChoiceLabel => string.IsNullOrWhiteSpace(Stream.Name) ? SourceName : Stream.Name;
    public override string ToString() => ChoiceLabel;
}

public sealed record NativePlaybackEntry(PlaybackEpisode Episode, IReadOnlyList<NativePlaybackLine> Lines)
{
    public override string ToString() => Episode.Title;
}
public sealed record NativePlaybackQueue(string Title, IReadOnlyList<NativePlaybackEntry> Entries);

public static class NativePlaybackQueues
{
    public static NativePlaybackQueue Create(
        string title, PlaybackSource source, IReadOnlyList<PlaybackEpisode> episodes,
        IReadOnlyList<PlaybackResult> results)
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

        return new NativePlaybackQueue(title, entries);
    }

    public static bool CanResume(long time, long previousLength, long newLength)
        => time > 0 && previousLength > 0 && newLength > time
           && Math.Abs(previousLength - newLength) <= Math.Max(5_000, previousLength / 20);
}
