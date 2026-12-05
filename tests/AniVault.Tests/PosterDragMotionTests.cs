using AniVault.Controls;

namespace AniVault.Tests;

public class PosterDragMotionTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void FastReleaseProjectsSeveralPostersInEitherDirection(int direction)
    {
        var motion = new PosterDragMotion();
        motion.Start(100, 1000);
        motion.Record(100 + direction * 100, 1050);

        var speed = motion.ReleaseVelocity(100 + direction * 160, 1080);
        var travel = PosterDragMotion.Travel(speed);
        var duration = PosterDragMotion.GlideDuration(travel, speed);

        Assert.Equal(direction * 2000d, speed);
        Assert.True(travel * direction > 3 * 120);
        Assert.Equal(speed, 2 * travel / duration.TotalSeconds, precision: 0);
    }

    [Fact]
    public void WaitingBeforeReleaseDiscardsEarlierMotion()
    {
        var motion = new PosterDragMotion();
        motion.Start(0, 1000);
        motion.Record(130, 1050);

        Assert.Equal(0d, motion.ReleaseVelocity(130, 1170));
    }
}
