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
    public void BilibiliCatalogFindsTheSeasonAndRejectsSharedOrAmbiguousEntries()
    {
        Assert.Equal(28220978, BilibiliDanmakuCatalog.FindMediaId("轻音少女 第一季", []));
        Assert.Equal(28220984, BilibiliDanmakuCatalog.FindMediaId("輕音少女 第2季", ["轻音少女"]));
        Assert.Null(BilibiliDanmakuCatalog.FindMediaId("轻音少女 第三季", ["轻音少女"]));
        Assert.Null(BilibiliDanmakuCatalog.FindMediaId("86 -不存在的战区- 第二季", []));
        Assert.Null(BilibiliDanmakuCatalog.FindMediaId("同名作品 第二季", [],
            [new(11, ["同名作品 第二季"]), new(12, ["同名作品 第二季"])]));
    }

    [Fact]
    public async Task BilibiliCidMatchSharesSeasonRequestsAndPersistsAcrossServiceRestarts()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        var secrets = new SecureSettingsService(settings);
        var calls = new List<Uri>();
        var http = new FakeHttpClientFactory()
            .OnRequest("/media?media_id=28220984", request =>
            {
                calls.Add(request.RequestUri!);
                return """{"code":0,"result":{"media_id":28220984,"season_id":99}}""";
            })
            .OnRequest("/season?season_id=99", request =>
            {
                calls.Add(request.RequestUri!);
                return """
                    {"code":0,"result":{"media_id":28220984,"season_id":99,"episodes":[
                    {"title":"1","cid":901},{"title":"第２話","cid":902},{"title":"2.5","cid":903},
                    {"title":"3","cid":904},{"title":"3","cid":905}],"section":[{"episodes":[{"title":"4","cid":906}]}]}}
                    """;
            })
            .OnRequest("/901.xml", request => RecordBilibiliXml(request, calls))
            .OnRequest("/902.xml", request => RecordBilibiliXml(request, calls))
            .OnRequest("/950.xml", request => RecordBilibiliXml(request, calls));
        var catalog = new PlaybackCatalog(http, settings, secrets);
        var entries = Enumerable.Range(1, 4)
            .Select(number => new NativePlaybackEntry(new("本集", new("https://example.com/episode"), number), [])).ToArray();
        var queue = new NativePlaybackQueue("轻音少女 第二季", entries) { LibraryId = 4 };

        using (var source = new DanmakuSource(http, catalog, settings, secrets))
        {
            Assert.Null(await source.FetchForEpisodeAsync(queue, entries[0], false, CancellationToken.None));
            Assert.Empty(calls);

            var requests = Enumerable.Repeat(entries[0], 3).Append(entries[1])
                .Select(entry => source.FetchForEpisodeAsync(queue, entry, false, CancellationToken.None, PlaybackProvider.Xifan));
            foreach (var stream in await Task.WhenAll(requests))
            {
                await using var xml = Assert.IsAssignableFrom<System.IO.Stream>(stream);
                Assert.Equal(1, DanmakuTrack.Read(xml, CancellationToken.None).Count);
            }
            Assert.Null(await source.FetchForEpisodeAsync(queue, entries[2], false, CancellationToken.None, PlaybackProvider.Girigiri));
            Assert.Null(await source.FetchForEpisodeAsync(queue, entries[3], false, CancellationToken.None, PlaybackProvider.Girigiri));
            Assert.Equal(4, calls.Count);
        }

        using var restarted = new DanmakuSource(http, catalog, new SettingsService(library), secrets);
        await using var remembered = await restarted.FetchForEpisodeAsync(queue, entries[0], false, CancellationToken.None, PlaybackProvider.Girigiri);
        Assert.NotNull(remembered);
        Assert.Equal("/901.xml", calls.Last().AbsolutePath);
        Assert.Equal(5, calls.Count);
        await restarted.RememberBilibiliAsync(queue, entries[0], 950, CancellationToken.None);
        await using var manual = await restarted.FetchForEpisodeAsync(queue, entries[0], false, CancellationToken.None, PlaybackProvider.Girigiri);
        Assert.NotNull(manual);
        Assert.Equal("/950.xml", calls.Last().AbsolutePath);
    }

    [Theory]
    [InlineData(429, "application/json")]
    [InlineData(412, "application/json")]
    [InlineData(200, "application/json")]
    [InlineData(200, "text/html")]
    public async Task BilibiliAccessRestrictionStopsOtherAutomaticLookups(int status, string contentType)
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        var secrets = new SecureSettingsService(settings);
        await DanDanCredentials.SaveAsync(secrets, new("sample-app", "sample-secret"));
        var count = 0;
        var http = new FakeHttpClientFactory().OnResponse("/pgc/view/web/media", _ =>
        {
            count++;
            return new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent(contentType == "text/html" ? "<html>Verification</html>" : """{"code":-412}""", null, contentType),
            };
        });
        using var source = new DanmakuSource(http, new PlaybackCatalog(http, settings, secrets), settings, secrets);
        var entry = new NativePlaybackEntry(new("本集", new("https://example.com/episode"), 1), []);
        Assert.Null(await source.FetchForEpisodeAsync(new("轻音少女", [entry]), entry, false, CancellationToken.None, PlaybackProvider.Xifan));
        Assert.Null(await source.FetchForEpisodeAsync(new("轻音少女 第二季", [entry]), entry, false, CancellationToken.None, PlaybackProvider.Girigiri));
        Assert.Equal(1, count);
    }

    private static string RecordBilibiliXml(HttpRequestMessage request, List<Uri> calls)
    {
        calls.Add(request.RequestUri!);
        return """<i><d p="1,1,25,16777215">本集弹幕</d></i>""";
    }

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
