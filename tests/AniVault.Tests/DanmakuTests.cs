using System.IO;
using System.Text;
using System.Xml;
using AniVault.Playback;
using AniVault.Services;
using Microsoft.Extensions.Logging.Abstractions;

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
        var options = new DanmakuDisplayOptions();

        Assert.Equal(2, track.At(1900, DanmakuDensity.Low, options).Count());
        Assert.Equal(5, track.At(1900, DanmakuDensity.Medium, options).Count());
        Assert.Equal(10, track.At(1900, DanmakuDensity.High, options).Count());
        Assert.Equal(12, track.At(1900, DanmakuDensity.All, options).Count());
        Assert.Empty(track.At(900, DanmakuDensity.All, options));
        Assert.Equal("later", Assert.Single(track.At(121_000, DanmakuDensity.Medium, options)).Comment.Text);
        Assert.Equal("item 0", Assert.Single(track.At(1000, DanmakuDensity.Medium, options)).Comment.Text);
    }

    [Fact]
    public void HiddenTypesDoNotConsumeDensityAndScrollSpeedChangesOnlyScrollingLifetime()
    {
        using var xml = new MemoryStream("""
            <i><d p="1,1,20,16777215">Scroll</d><d p="1.1,5,20,16777215">Top</d>
            <d p="1.2,4,20,16777215">Bottom</d></i>
            """u8.ToArray());
        var track = DanmakuTrack.Read(xml, CancellationToken.None);
        var options = new DanmakuDisplayOptions(ShowScrolling: false);
        Assert.Equal(["Top", "Bottom"], track.At(1400, DanmakuDensity.Low, options).Select(row => row.Comment.Text));
        Assert.Equal("Top", Assert.Single(track.At(1400, DanmakuDensity.All, options with { ShowBottom = false })).Comment.Text);
        Assert.Equal("Bottom", Assert.Single(track.At(1400, DanmakuDensity.All, options with { ShowTop = false })).Comment.Text);
        Assert.Equal(["Top", "Bottom"], track.At(4800, DanmakuDensity.All,
            options with { ShowScrolling = true, ScrollSpeed = 200 }).Select(row => row.Comment.Text));
        Assert.Equal("Scroll", Assert.Single(track.At(10_000, DanmakuDensity.All,
            options with { ShowScrolling = true, ScrollSpeed = 50 })).Comment.Text);
    }

    [Fact]
    public async Task DisplaySettingsArePublishedAndTheLatestValuesSurviveRestart()
    {
        using var library = new TestLibrary();
        var store = new SettingsService(library);
        var settings = new DanmakuSettingsService(store, NullLogger<DanmakuSettingsService>.Instance);
        await settings.LoadAsync();
        Assert.Equal(new DanmakuDisplayOptions(), settings.Current);

        var options = new DanmakuDisplayOptions(false, false, false, 36, 65, 150, 35);
        DanmakuDisplayOptions? current = null;
        settings.PropertyChanged += (_, _) => current = settings.Current;
        var earlier = settings.SaveAsync(options with { FontSize = 18 });
        var latest = settings.SaveAsync(options);
        Assert.Equal(options, current);
        await Task.WhenAll(earlier, latest);

        var restarted = new DanmakuSettingsService(store, NullLogger<DanmakuSettingsService>.Instance);
        await restarted.LoadAsync();
        Assert.Equal(options, restarted.Current);
    }

    [Fact]
    public void GamerJsonImportPreservesPlacementAndDecisecondTiming()
    {
        using var input = new MemoryStream("""
            [{"time":34,"position":1,"color":"#fedcba","text":"頂部"},
             {"time":40,"position":2,"color":"#ffffff","text":"底部"}]
            """u8.ToArray());
        var track = DanmakuTrack.ReadGamer(input, CancellationToken.None);
        Assert.Equal(2, track.Count);
        Assert.Empty(track.At(3399, DanmakuDensity.All, new()));
        var top = Assert.Single(track.At(3400, DanmakuDensity.All, new())).Comment;
        Assert.Equal(("頂部", 5, 0xfedcba), (top.Text, top.Mode, top.Color));
        Assert.Equal(4, Assert.Single(track.At(4000, DanmakuDensity.All, new(ShowTop: false))).Comment.Mode);
    }

    [Fact]
    public void RejectsExternalEntities()
    {
        using var stream = new MemoryStream("""<!DOCTYPE i [<!ENTITY x SYSTEM "file:///unread.xml">]><i>&x;</i>"""u8.ToArray());
        Assert.Throws<XmlException>(() => DanmakuTrack.Read(stream, CancellationToken.None));
    }
}
