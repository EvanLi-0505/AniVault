using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AniVault.Metadata;
using AniVault.Models;
using AniVault.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace AniVault.Tests;

public class AnimeScheduleTests
{
    [Fact]
    public void WeeklyScheduleUsesLocalMondayAndStopsAtTheAnnouncedEnd()
    {
        using var feed = JsonDocument.Parse("""
            { "items": [{
                "title": "Original", "titleTranslate": {"zh-Hans":["简体标题"]},
                "begin": "2026-12-06T17:00:00Z", "end": "2026-12-14T12:00:00Z",
                "broadcast": "R/2026-12-06T17:00:00Z/P7D",
                "sites": [{"site":"bangumi","id":"123"}]
            }] }
            """);
        var snapshot = AnimeSchedule.Parse(feed.RootElement, new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero));
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC+08", TimeSpan.FromHours(8), "UTC+08", "UTC+08");

        var first = Assert.Single(AnimeSchedule.ForWeek(snapshot, new DateOnly(2026, 12, 7), zone));
        Assert.Equal(new DateOnly(2026, 12, 7), first.Date);
        Assert.Equal(new TimeOnly(1, 0), first.Time);
        Assert.Equal("简体标题", first.Title.ChineseTitle);
        Assert.Equal(123, first.Title.BangumiId);
        Assert.False(first.IsProjected);
        Assert.True(Assert.Single(AnimeSchedule.ForWeek(snapshot, new DateOnly(2026, 12, 14), zone)).IsProjected);
        Assert.Empty(AnimeSchedule.ForWeek(snapshot, new DateOnly(2026, 12, 21), zone));
    }

    [Fact]
    public void PremiereDoesNotUseARecurringTimeslotFromAnotherDate()
    {
        var premiere = new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero);
        var title = new AnimeScheduleTitle("Title", null, null, null, premiere, premiere.AddDays(2), null, "P7D");
        var snapshot = new AnimeScheduleSnapshot(premiere, [title]);

        var preview = Assert.Single(AnimeSchedule.Premieres(snapshot, new DateOnly(2026, 12, 5), TimeZoneInfo.Utc));
        Assert.Equal(new DateOnly(2026, 12, 10), preview.Date);
        Assert.Null(preview.Time);
    }

    [Fact]
    public void MonthlyRecurrenceUsesTheOriginalDayWhenPossible()
    {
        var start = new DateTimeOffset(2027, 1, 31, 14, 0, 0, TimeSpan.Zero);
        var title = new AnimeScheduleTitle("Monthly", null, null, null, start, start, null, "P1M");
        var snapshot = new AnimeScheduleSnapshot(start, [title]);

        Assert.Equal(new DateOnly(2027, 2, 28),
            Assert.Single(AnimeSchedule.ForWeek(snapshot, new DateOnly(2027, 2, 22), TimeZoneInfo.Utc)).Date);
        Assert.Equal(new DateOnly(2027, 3, 31),
            Assert.Single(AnimeSchedule.ForWeek(snapshot, new DateOnly(2027, 3, 29), TimeZoneInfo.Utc)).Date);
    }

    [Fact]
    public async Task LocalReadAndDisabledRefreshDoNotRequestData()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        await settings.SetAsync(SettingKeys.OnlineSearchEnabled, "false");
        using var handler = new ScheduleHttpHandler();
        using var client = new HttpClient(handler);
        var service = new AnimeScheduleService(new ScheduleClientFactory(client), settings, library.Paths,
            NullLogger<AnimeScheduleService>.Instance);

        Assert.NotEmpty((await service.ReadLocalAsync()).Titles);
        Assert.Null(await service.RefreshAsync(CancellationToken.None));
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task FailedRefreshKeepsLastValidSnapshot()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        using var handler = new ScheduleHttpHandler
        {
            Body = JsonSerializer.Serialize(new
            {
                items = new[] { new { title = "Cached fixture", begin = DateTimeOffset.UtcNow.ToString("O") } },
            }),
        };
        using var client = new HttpClient(handler);
        var service = new AnimeScheduleService(new ScheduleClientFactory(client), settings, library.Paths,
            NullLogger<AnimeScheduleService>.Instance);

        Assert.NotNull(await service.RefreshAsync(CancellationToken.None));
        handler.Body = "{}";
        await Assert.ThrowsAsync<JsonException>(() => service.RefreshAsync(CancellationToken.None));
        Assert.Equal("Cached fixture", (await service.ReadLocalAsync()).Titles.Single().OriginalTitle);
        Assert.Equal(2, handler.RequestCount);
    }

    private sealed class ScheduleClientFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class ScheduleHttpHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public string Body { get; set; } = "{}";

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Body) });
        }
    }
}
