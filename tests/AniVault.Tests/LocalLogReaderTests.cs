using System.IO;
using AniVault.Services;
using AniVault.Services.Logging;
using AniVault.ViewModels;
using Microsoft.Extensions.Logging;

namespace AniVault.Tests;

public sealed class LocalLogReaderTests
{
    [Fact]
    public async Task ReadsCurrentAndRotatedLogsWithMultilineDetails()
    {
        using var library = new TestLibrary();
        var reader = new FileLoggerProvider(library.Paths);
        await File.WriteAllTextAsync(Path.Combine(library.Paths.LogsDirectory, "app.log.1"), """
            2026-12-10 10:00:00.000 [INF] AniVault - Startup
            2026-12-10 10:01:00.000 [WRN] AniVault.Playback - Source unavailable
            additional information [ERR]
            """);
        await File.WriteAllTextAsync(Path.Combine(library.Paths.LogsDirectory, "app.log"), """
            2026-12-10 10:02:00.000 [ERR] AniVault - 失败
            System.IO.IOException: CANNOT open file
            2026-12-10 10:03:00.000 [CRT] AniVault - Final entry
            """);

        var entries = await reader.ReadRecentAsync();

        Assert.Equal(new[] { LogLevel.Critical, LogLevel.Error, LogLevel.Warning, LogLevel.Information },
            entries.Select(entry => entry.Level));
        Assert.Contains("失败", entries[1].Text, StringComparison.Ordinal);
        Assert.Contains("CANNOT open file", entries[1].Text, StringComparison.Ordinal);
        Assert.Contains("additional information [ERR]", entries[2].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LimitsTheSnapshotAndIgnoresARecordCutOffByTheByteLimit()
    {
        using var library = new TestLibrary();
        var reader = new FileLoggerProvider(library.Paths);
        var path = Path.Combine(library.Paths.LogsDirectory, "app.log");
        Assert.Empty(await reader.ReadRecentAsync());
        await File.WriteAllTextAsync(path, "2026-12-10 10:00:00.000 [INF] AniVault - " + new string('际', 150_000)
            + "\n2026-12-10 10:01:00.000 [WRN] AniVault - New entry");
        var latest = Assert.Single(await reader.ReadRecentAsync());
        Assert.Equal(LogLevel.Warning, latest.Level);
        Assert.DoesNotContain('\uFFFD', latest.Text);

        await File.WriteAllLinesAsync(path, Enumerable.Range(0, FileLoggerProvider.RecentEntryLimit + 2)
            .Select(number => $"2026-12-10 10:02:00.000 [INF] AniVault - Entry {number}"));
        var bounded = await reader.ReadRecentAsync();
        Assert.Equal(FileLoggerProvider.RecentEntryLimit, bounded.Count);
        Assert.EndsWith($"Entry {FileLoggerProvider.RecentEntryLimit + 1}", bounded[0].Text, StringComparison.Ordinal);
        Assert.EndsWith("Entry 2", bounded[^1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheViewerCombinesSeverityAndCaseInsensitiveSearchIncludingExceptionText()
    {
        using var library = new TestLibrary();
        var reader = new FileLoggerProvider(library.Paths);
        var loc = new LocalizationService(new SettingsService(library));
        var viewer = new SettingsLogsViewModel(reader, loc, new DialogService());
        var path = Path.Combine(library.Paths.LogsDirectory, "app.log");
        await File.WriteAllTextAsync(path, """
            2026-12-10 10:00:00.000 [INF] AniVault - unrelated playback
            2026-12-10 10:00:01.000 [WRN] AniVault - playback delayed
            2026-12-10 10:00:02.000 [ERR] AniVault - failed
            System.IO.IOException: PLAYBACK unavailable
            """);

        await viewer.LoadAsync();
        viewer.Level = LogLevel.Error;
        viewer.Keyword = "  playback  ";
        Assert.Contains("PLAYBACK unavailable", viewer.Preview, StringComparison.Ordinal);
        Assert.DoesNotContain("playback delayed", viewer.Preview, StringComparison.Ordinal);
        Assert.Equal(loc.Format("Settings.Logs.Results", 1, 3), viewer.Summary);
        Assert.True(viewer.ExportSummaryCommand.CanExecute(null));

        viewer.Keyword = "missing keyword";
        Assert.Empty(viewer.Preview);
        Assert.Equal(loc.Text("Settings.Logs.NoMatches"), viewer.Summary);
        Assert.False(viewer.ExportSummaryCommand.CanExecute(null));

        reader.Clear();
        await viewer.RefreshCommand.ExecuteAsync(null);
        Assert.Empty(viewer.Preview);
        Assert.Equal(loc.Text("Settings.Logs.Empty"), viewer.Summary);
    }
}
