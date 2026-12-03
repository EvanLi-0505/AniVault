using AniVault.Playback;

namespace AniVault.Tests;

public sealed class PlaybackRateTests
{
    [Fact]
    public void AdaptivePlaybackUsesMediaBytesWhenTheManifestCounterIsFrozen()
    {
        var before = new PlaybackTraffic(752, 43_898);
        var after = new PlaybackTraffic(752, 51_617);

        var rate = after.MeasureSince(before, TimeSpan.FromSeconds(1), adaptive: true);

        Assert.Equal(new PlaybackRate(PlaybackRateKind.Media, 61_752), rate);
    }

    [Fact]
    public void NativeTransferWinsAndARefreshedManifestDoesNotCountAsTheAdaptiveTransfer()
    {
        var before = new PlaybackTraffic(100, 100);
        var after = new PlaybackTraffic(600, 300);
        var elapsed = TimeSpan.FromSeconds(2);

        Assert.Equal(new PlaybackRate(PlaybackRateKind.Transfer, 2_000), after.MeasureSince(before, elapsed, adaptive: false));
        Assert.Equal(new PlaybackRate(PlaybackRateKind.Media, 800), after.MeasureSince(before, elapsed, adaptive: true));
    }

    [Fact]
    public void DistinguishesUnavailableCountersIdleAndPlaybackFromTheBuffer()
    {
        var elapsed = TimeSpan.FromSeconds(1);
        var previous = new PlaybackTraffic(500, 1_000);

        Assert.Equal(PlaybackRateKind.Unavailable, default(PlaybackTraffic).MeasureSince(default, elapsed, adaptive: true).Kind);
        Assert.Equal(new PlaybackRate(PlaybackRateKind.Transfer, 0), previous.MeasureSince(previous, elapsed, adaptive: false));
        Assert.Equal(new PlaybackRate(PlaybackRateKind.Media, 8_000),
            new PlaybackTraffic(500, 2_000).MeasureSince(previous, elapsed, adaptive: false));
    }

    [Fact]
    public void NativeCounterRolloverDoesNotLookLikeAStall()
    {
        var before = new PlaybackTraffic(uint.MaxValue - 999, 0);
        var after = new PlaybackTraffic(1_000, 0);

        Assert.Equal(new PlaybackRate(PlaybackRateKind.Transfer, 16_000),
            after.MeasureSince(before, TimeSpan.FromSeconds(1), adaptive: false));
    }
}
