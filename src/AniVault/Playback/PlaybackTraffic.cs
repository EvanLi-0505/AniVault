namespace AniVault.Playback;

internal enum PlaybackRateKind { Unavailable, Transfer, Media }

internal readonly record struct PlaybackRate(PlaybackRateKind Kind, double BitsPerSecond);

internal readonly record struct PlaybackTraffic(long ReceivedBytes, uint DemuxedBytes)
{
    public PlaybackRate MeasureSince(PlaybackTraffic previous, TimeSpan elapsed, bool adaptive)
    {
        if (elapsed <= TimeSpan.Zero)
        {
            return default;
        }

        var seconds = elapsed.TotalSeconds;
        var received = Delta(previous.ReceivedBytes, ReceivedBytes);
        var media = Delta(previous.DemuxedBytes, DemuxedBytes);

        // Adaptive streams can count only the playlist in the access statistics.
        if (!adaptive && received > 0)
        {
            return new(PlaybackRateKind.Transfer, received * 8 / seconds);
        }
        if (media > 0)
        {
            return new(PlaybackRateKind.Media, media * 8 / seconds);
        }
        if (!adaptive && ReceivedBytes > 0)
        {
            return new(PlaybackRateKind.Transfer, 0);
        }
        return DemuxedBytes > 0 ? new(PlaybackRateKind.Media, 0) : default;
    }

    private static long Delta(long before, long after)
    {
        if (after >= before)
        {
            return after - before;
        }
        // VLC exposes unsigned totals through 32-bit native fields.
        return before is > 0xF0000000 and <= uint.MaxValue && after < 0x10000000
            ? (1L << 32) + after - before : 0;
    }
}
