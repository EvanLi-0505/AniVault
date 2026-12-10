using System.Net;
using AniVault.Metadata;
using AniVault.Playback;

namespace AniVault.Tests;

public sealed class NativePlaybackQueueTests
{
    [Fact]
    public void Lines_Match_By_Episode_Number_And_Preserve_Source_Priority()
    {
        var first = new PlaybackSource("First", null, null);
        var second = new PlaybackSource("Second", null, null);
        var third = new PlaybackSource("Third", null, null);
        var main = Episode("one.mp4", 1);
        var alternate = Episode("one-hls.m3u8", 1);
        var queue = NativePlaybackQueues.Create("Example", first, [main],
        [
            new(first, [main], []),
            new(second, [Episode("two.mp4", 2), alternate, Episode("unnumbered.mp4", null)], []),
            new(third, [main], []),
        ]);

        var entry = Assert.Single(queue.Entries);
        Assert.Equal(main, entry.Episode);
        Assert.Equal([main.Url, alternate.Url], entry.Lines.Select(l => l.Stream.Url));
        Assert.Equal(["First", "Second"], entry.Lines.Select(l => l.Label));
    }

    [Fact]
    public void Ambiguous_And_Unnumbered_Episodes_Keep_Only_Their_Own_Lines()
    {
        var first = new PlaybackSource("First", null, null);
        var second = new PlaybackSource("Second", null, null);
        var main = Episode("one.mp4", 1);
        var unnumbered = Episode("extra.mp4", null);
        var queue = NativePlaybackQueues.Create("Example", first, [main, unnumbered],
        [
            new(second, [Episode("alternate.mp4", 1), Episode("special.mp4", 1), Episode("other.mp4", null)], []),
        ]);

        Assert.All(queue.Entries, entry => Assert.Equal(entry.Episode.Url, Assert.Single(entry.Lines).Stream.Url));
    }

    [Fact]
    public void A_Source_Requiring_Verification_Offers_Its_Search_Page()
    {
        var first = new PlaybackSource("First", null, null);
        var blocked = new PlaybackSource("Blocked", null, null, "https://blocked.example/search?q={title}",
            Provider: PlaybackProvider.Sakura);
        var episode = Episode("one.mp4", 1);
        var queue = NativePlaybackQueues.Create("Example", first, [episode], [], presets: [blocked]);
        var entry = Assert.Single(queue.Entries);
        var updated = NativePlaybackQueues.WithLoadedSources(queue, entry, new Dictionary<PlaybackSource, PlaybackResult>
        {
            [blocked] = new(blocked, [], [], Failed: true)
            {
                AccessFailure = new ProviderAccessException(HttpStatusCode.Forbidden, DateTimeOffset.UtcNow),
            },
        });

        var browser = Assert.Single(updated.Presets);
        Assert.Equal(PlaybackPresetState.Browser, browser.State);
        Assert.Equal(new Uri("https://blocked.example/search?q=Example"), browser.Website);
    }

    [Theory]
    [InlineData(120_000, 1_440_000, 1_437_000, true)]
    [InlineData(120_000, 1_440_000, 900_000, false)]
    [InlineData(0, 1_440_000, 1_440_000, false)]
    [InlineData(1_439_000, 1_440_000, 1_438_000, false)]
    public void Resume_Requires_A_Similar_Duration_With_Time_Remaining(long time, long previous, long current, bool allowed)
        => Assert.Equal(allowed, NativePlaybackQueues.CanResume(time, previous, current));

    private static PlaybackEpisode Episode(string file, int? number)
        => new(file, new Uri($"https://example.com/{file}"), number);
}
