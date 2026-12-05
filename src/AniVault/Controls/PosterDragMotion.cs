namespace AniVault.Controls;

/// <summary>Estimates release velocity from recent pointer motion in device-independent pixels.</summary>
internal sealed class PosterDragMotion
{
    private const int SampleWindowMs = 100;
    private const double MaximumSpeed = 2200;
    private const double Deceleration = 2200;
    private readonly Queue<(double Position, int Timestamp)> _samples = new();

    public void Start(double position, int timestamp)
    {
        _samples.Clear();
        Record(position, timestamp);
    }

    public void Record(double position, int timestamp)
    {
        while (_samples.TryPeek(out var sample) && Elapsed(sample.Timestamp, timestamp) > SampleWindowMs)
        {
            _samples.Dequeue();
        }
        _samples.Enqueue((position, timestamp));
    }

    public double ReleaseVelocity(double position, int timestamp)
    {
        Record(position, timestamp);
        var (earliestPosition, earliestTimestamp) = _samples.Peek();
        var elapsed = Elapsed(earliestTimestamp, timestamp);
        if (elapsed < 8)
        {
            return 0;
        }

        var speed = Math.Clamp((position - earliestPosition) * 1000 / elapsed, -MaximumSpeed, MaximumSpeed);
        return Math.Abs(speed) < 60 ? 0 : speed;
    }

    public static double Travel(double speed) => speed * Math.Abs(speed) / (2 * Deceleration);

    // A quadratic ease-out covering this distance starts at the measured speed and ends at zero.
    public static TimeSpan GlideDuration(double distance, double speed)
        => distance * speed > 0
            ? TimeSpan.FromSeconds(Math.Min(2 * distance / speed, 1.15))
            : TimeSpan.FromMilliseconds(200);

    private static uint Elapsed(int start, int end) => unchecked((uint)(end - start));
}
