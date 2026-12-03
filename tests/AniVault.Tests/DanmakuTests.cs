using System.IO;
using System.Text;
using System.Xml;
using AniVault.Playback;

namespace AniVault.Tests;

public sealed class DanmakuTests
{
    [Fact]
    public void DensityAndVisibleWindowFollowThePlaybackTimestampAcrossSeeks()
    {
        var clustered = string.Concat(Enumerable.Range(0, 12)
            .Select(i => $"<d p=\"1.{i:00},1,25,16777215\">item {i}</d>"));
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
            $"<i><d p=\"120.5,5,25,16777215\">later</d>{clustered}<d p=\"NaN,1,25,0\">invalid</d></i>"));
        var track = DanmakuTrack.Read(stream, CancellationToken.None);

        Assert.Equal(2, track.At(1900, DanmakuDensity.Low).Count());
        Assert.Equal(5, track.At(1900, DanmakuDensity.Medium).Count());
        Assert.Equal(10, track.At(1900, DanmakuDensity.High).Count());
        Assert.Equal(12, track.At(1900, DanmakuDensity.All).Count());
        Assert.Empty(track.At(900, DanmakuDensity.All));
        Assert.Equal("later", Assert.Single(track.At(121_000, DanmakuDensity.Medium)).Comment.Text);
        Assert.Equal("item 0", Assert.Single(track.At(1000, DanmakuDensity.Medium)).Comment.Text);
    }

    [Fact]
    public void RejectsExternalEntities()
    {
        using var stream = new MemoryStream("""<!DOCTYPE i [<!ENTITY x SYSTEM "file:///unread.xml">]><i>&x;</i>"""u8.ToArray());
        Assert.Throws<XmlException>(() => DanmakuTrack.Read(stream, CancellationToken.None));
    }
}
