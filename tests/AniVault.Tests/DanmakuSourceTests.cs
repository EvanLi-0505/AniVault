using System.Net;
using System.Net.Http;
using System.Text.Json;
using AniVault.Metadata;
using AniVault.Models;
using AniVault.Playback;
using AniVault.Services;

namespace AniVault.Tests;

public sealed class DanmakuSourceTests
{
    [Fact]
    public async Task DanDanPlaySignsRequestsCachesTheMatchAndKeepsAuthOffTheRelatedCdn()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        var secrets = new SecureSettingsService(settings);
        await DanDanCredentials.SaveAsync(secrets, new("sample-app", "sample-secret"));
        var requests = 0;
        var http = new FakeHttpClientFactory()
            .OnRequest("/search/episodes", request =>
            {
                requests++;
                Assert.Equal("sample-app", Assert.Single(request.Headers.GetValues("X-AppId")));
                Assert.True(request.Headers.Contains("X-Timestamp"));
                Assert.True(request.Headers.Contains("X-Signature"));
                Assert.False(request.Headers.Contains("X-AppSecret"));
                return """{"animes":[{"animeTitle":"示例 第二季","episodes":[{"episodeId":123,"episodeTitle":"第2話 本集"}]}]}""";
            })
            .OnResponse("/comment/123?withRelated=true", request =>
            {
                requests++;
                Assert.True(request.Headers.Contains("X-Signature"));
                return new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    Headers = { Location = new("https://cdn.dandanplay.net/fixture.json") },
                };
            })
            .OnRequest("/fixture.json", request =>
            {
                requests++;
                Assert.False(request.Headers.Contains("X-AppId"));
                Assert.False(request.Headers.Contains("X-Signature"));
                return """{"comments":[{"p":"1,4,16777215,a","m":"底部<span>"},{"p":"1,4,16777215,b","m":"底部<span>"}]}""";
            });
        var catalog = new PlaybackCatalog(http, settings, secrets);
        using var source = new DanmakuSource(http, catalog, settings, secrets);
        var entry = new NativePlaybackEntry(new("本集", new("https://example.com/ep2"), 2), []);
        var queue = new NativePlaybackQueue("示例 第二季", [entry]);

        for (var i = 0; i < 2; i++)
        {
            await using var xml = Assert.IsAssignableFrom<System.IO.Stream>(
                await source.FetchForEpisodeAsync(queue, entry, true, CancellationToken.None));
            var track = DanmakuTrack.Read(xml, CancellationToken.None);
            Assert.Equal(1, track.Count);
            Assert.Equal("底部<span>", Assert.Single(track.At(1000, DanmakuDensity.All, new())).Comment.Text);
        }
        Assert.Equal(3, requests);
        await settings.SetAsync(SettingKeys.OnlineSearchEnabled, "false");
        Assert.Null(await source.FetchForEpisodeAsync(queue, entry, true, CancellationToken.None));
        Assert.Equal(3, requests);
    }

    [Fact]
    public void EpisodeMatchingRejectsWrongSeasonsAndConflictingEpisodeIds()
    {
        using var data = JsonDocument.Parse("""
            {"animes":[{"animeTitle":"作品","episodes":[{"episodeId":1,"episodeTitle":"第1话"}]},
                       {"animeTitle":"作品 第二季","episodes":[{"episodeId":2,"episodeTitle":"EP 1"},{"episodeId":3,"episodeTitle":"第1話 特典"}]}]}
            """);
        Assert.Equal(1, DanmakuSource.MatchDanDanEpisode(data.RootElement, "作品", [], 1));
        Assert.Null(DanmakuSource.MatchDanDanEpisode(data.RootElement, "作品 第二季", [], 1));
        Assert.Null(DanmakuSource.MatchDanDanEpisode(data.RootElement, "作品 第三季", [], 1));
        Assert.Null(DanmakuSource.FindBilibiliCid(new("https://www.bilibili.com.example.com/video/?cid=1")));
        Assert.Equal(123, DanmakuSource.FindBilibiliCid(new("https://comment.bilibili.com/123.xml")));
    }
}
