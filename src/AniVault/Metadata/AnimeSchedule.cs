using System.Globalization;
using System.Text.Json;

namespace AniVault.Metadata;

public sealed record AnimeScheduleTitle(
    string OriginalTitle, string? ChineseTitle, string? EnglishTitle, int? BangumiId,
    DateTimeOffset? PremiereAt, DateTimeOffset? BroadcastAt, DateTimeOffset? EndAt, string? Repeat);

public sealed record AnimeScheduleSnapshot(DateTimeOffset RetrievedAt, AnimeScheduleTitle[] Titles);

internal sealed record AnimeScheduleEntry(AnimeScheduleTitle Title, DateOnly Date, TimeOnly? Time, bool IsProjected);

internal static class AnimeSchedule
{
    internal static AnimeScheduleSnapshot Parse(JsonElement feed, DateTimeOffset retrievedAt)
    {
        if (feed.ValueKind != JsonValueKind.Object || !feed.TryGetProperty("items", out var items) ||
            items.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Missing schedule items.");
        }

        var cutoff = retrievedAt.AddMonths(-6);
        var titles = new List<AnimeScheduleTitle>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || ReadString(item, "title") is not { } name ||
                string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var premiere = ReadDate(ReadString(item, "begin"));
            var end = ReadDate(ReadString(item, "end"));
            var rule = ReadString(item, "broadcast")?.Split('/');
            var broadcast = rule is ["R", _, "P0D" or "P1D" or "P7D" or "P1M"] ? ReadDate(rule[1]) : null;
            if ((end ?? broadcast ?? premiere) is not { } latest || latest < cutoff)
            {
                continue;
            }

            int? subjectId = null;
            if (item.TryGetProperty("sites", out var sites) && sites.ValueKind == JsonValueKind.Array)
            {
                foreach (var site in sites.EnumerateArray())
                {
                    if (ReadString(site, "site") == "bangumi" && int.TryParse(ReadString(site, "id"), out var id) && id > 0)
                    {
                        subjectId = id;
                        break;
                    }
                }
            }
            item.TryGetProperty("titleTranslate", out var translations);
            var chinese = FirstTranslation(translations, "zh-Hans") ?? FirstTranslation(translations, "zh-Hant");
            titles.Add(new(name, chinese, FirstTranslation(translations, "en"), subjectId, premiere, broadcast, end,
                broadcast is not null ? rule![2] : null));
        }

        if (titles.Count == 0)
        {
            throw new JsonException("The schedule feed contains no recent titles.");
        }
        return new AnimeScheduleSnapshot(retrievedAt, titles.DistinctBy(t => (t.OriginalTitle, t.PremiereAt)).ToArray());
    }

    internal static DateOnly LocalDate(DateTimeOffset value, TimeZoneInfo zone) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(value, zone).DateTime);

    internal static DateOnly MondayOf(DateOnly date) => date.AddDays(-((int)date.DayOfWeek + 6) % 7);

    internal static IEnumerable<AnimeScheduleEntry> ForWeek(
        AnimeScheduleSnapshot snapshot, DateOnly from, TimeZoneInfo zone)
    {
        var until = from.AddDays(7);
        foreach (var title in snapshot.Titles)
        {
            if (title.BroadcastAt is not { } start)
            {
                if (title.PremiereAt is { } premiere && LocalDate(premiere, zone) is var date && date >= from && date < until)
                {
                    yield return new(title, date, null, false);
                }
                continue;
            }

            var lastDay = title.EndAt is { } end
                ? LocalDate(end, zone)
                : EstimateLimit(LocalDate(start, zone), title.Repeat);
            if (lastDay < from)
            {
                continue;
            }
            foreach (var airing in Occurrences(start, title.Repeat, from, until, zone))
            {
                var date = LocalDate(airing, zone);
                if (date <= lastDay)
                {
                    yield return new(title, date, TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(airing, zone).DateTime),
                        airing != start);
                }
            }
        }
    }

    private static DateOnly EstimateLimit(DateOnly first, string? rule) => rule switch
    {
        "P1D" => first.AddDays(30),
        "P7D" => first.AddDays(7 * 12),
        "P1M" => first.AddMonths(5),
        _ => first,
    };

    internal static IEnumerable<AnimeScheduleEntry> Premieres(
        AnimeScheduleSnapshot snapshot, DateOnly from, TimeZoneInfo zone)
    {
        var until = from.AddDays(90);
        foreach (var title in snapshot.Titles)
        {
            if (title.PremiereAt is not { } premiere)
            {
                continue;
            }
            var date = LocalDate(premiere, zone);
            if (date >= from && date < until)
            {
                // A changed recurring timeslot must not be attributed to the premiere.
                TimeOnly? time = title.BroadcastAt is { } timeOfDay && LocalDate(timeOfDay, zone) == date
                    ? TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeOfDay, zone).DateTime)
                    : null;
                yield return new(title, date, time, false);
            }
        }
    }

    private static IEnumerable<DateTimeOffset> Occurrences(
        DateTimeOffset start, string? rule, DateOnly from, DateOnly until, TimeZoneInfo zone)
    {
        var first = LocalDate(start, zone);
        var difference = Math.Max(from.DayNumber - first.DayNumber - 1, 0);
        var step = rule switch
        {
            "P1D" => difference,
            "P7D" => difference / 7,
            "P1M" => Math.Max((from.Year - first.Year) * 12 + from.Month - first.Month - 1, 0),
            _ => 0,
        };

        for (; ; step++)
        {
            var airing = rule switch
            {
                "P1D" => start.AddDays(step),
                "P7D" => start.AddDays(step * 7),
                "P1M" => start.AddMonths(step),
                _ => start,
            };
            var date = LocalDate(airing, zone);
            if (date >= until)
            {
                yield break;
            }
            if (date >= from)
            {
                yield return airing;
            }
            if (rule is not ("P1D" or "P7D" or "P1M"))
            {
                yield break;
            }
        }
    }

    private static DateTimeOffset? ReadDate(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) &&
        date.Year is >= 1900 and <= 2200 ? date : null;

    private static string? ReadString(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var property) &&
        property.ValueKind == JsonValueKind.String ? property.GetString() : null;

    private static string? FirstTranslation(JsonElement element, string key)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var list) &&
            list.ValueKind == JsonValueKind.Array)
        {
            foreach (var title in list.EnumerateArray())
            {
                if (title.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(title.GetString()))
                {
                    return title.GetString();
                }
            }
        }
        return null;
    }
}
