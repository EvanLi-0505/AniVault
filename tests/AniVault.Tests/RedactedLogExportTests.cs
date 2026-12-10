using System.IO;
using AniVault.Services.Logging;
using Microsoft.Extensions.Logging;

namespace AniVault.Tests;

public sealed class RedactedLogExportTests
{
    [Fact]
    public async Task ExportsOnlyRecognizedFieldsAndOmitsFreeText()
    {
        var entries = new LocalLogEntry[]
        {
            new(LogLevel.Warning, """
                2026-12-11 09:07:53.500 [WRN] AniVault.Metadata.ProviderRequestHandler - Provider HTTP Search private.example returned 429. Paused until secret after 21 ms.
                API Key=secret
                """),
            new(LogLevel.Information, """2026-12-11 09:07:52.400 [INF] AniVault.Playback.PlaybackCatalog - Playback Episodes Private source HTTP 403 in 120 ms."""),
            new(LogLevel.Error, """2026-12-11 09:07:51.300 [ERR] AniVault.Services.Backup.BackupService - Could not open C:\Users\example\library.db."""),
            new(LogLevel.Error, """2026-12-11 09:07:50.200 [ERR] secret-category - Failure"""),
        };

        var text = RedactedLogExport.Format(entries, "Diagnostic summary");
        Assert.Contains("2026-12-11 09:07:53.500\tWarning\tNetwork\tSearch HTTP 429", text, StringComparison.Ordinal);
        Assert.Contains("Information\tPlayback\tEpisodes HTTP 403 120 ms", text, StringComparison.Ordinal);
        Assert.Contains("Error\tBackup", text, StringComparison.Ordinal);
        Assert.DoesNotContain("private.example", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Private source", text, StringComparison.Ordinal);
        Assert.DoesNotContain("library.db", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);

        using var library = new TestLibrary();
        var path = Path.Combine(library.DataDirectory, "diagnostics.txt");
        await File.WriteAllTextAsync(path, "previous export");
        await RedactedLogExport.WriteAsync(path, entries, "Diagnostic summary");
        Assert.Equal(text, await File.ReadAllTextAsync(path));
        Assert.Empty(Directory.GetFiles(library.DataDirectory, "diagnostics.txt.*.tmp"));
    }
}
