using System.IO;
using System.IO.Compression;
using System.Text.Json;
using AniVault.Data;
using AniVault.Models;
using AniVault.Playback;
using AniVault.Services;
using AniVault.Services.Backup;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AniVault.Tests;

public sealed class PlaybackBackupTests
{
    [Fact]
    public async Task StagedBackupRestoresSourceOrderOverridesAndDownloadPreferences()
    {
        using var original = new TestLibrary();
        using var destination = new TestLibrary();
        var originalSettings = new SettingsService(original);
        var http = new FakeHttpClientFactory();
        var originalCatalog = new PlaybackCatalog(http, originalSettings, new SecureSettingsService(originalSettings));
        await originalSettings.SetAsync("playback.customSources", """
            [{"Name":"Legacy feed","UrlTemplate":"https://feed.example/?q={title}","IsPreset":true},
             {"Name":"Legacy browser entry","UrlTemplate":"https://browser.example/","BrowserOnly":true}]
            """);
        await originalSettings.SetAsync("playback.builtInSources", """
            {"Playback.Xifan":{"Address":"https://site.example/","ApiOrigin":"https://api.example/","IsPreset":true,"AutoLoadEpisodes":true},
             "Playback.Girigiri":{"Disabled":true}}
            """);
        var initial = await originalCatalog.GetSourceCardsAsync();
        var xifan = initial.Single(card => card.BuiltIn?.Id == "Playback.Xifan");
        string[] expectedOrder = [xifan.Id, initial[1].Id, initial[0].Id];
        await originalCatalog.SaveSourceOrderAsync(expectedOrder);

        var defaultFolder = Directory.CreateDirectory(Path.Combine(original.DataDirectory, "Downloads")).FullName;
        var lastFolder = Directory.CreateDirectory(Path.Combine(original.DataDirectory, "Last downloads")).FullName;
        var preferences = new DownloadDefaults(defaultFolder, ReuseFolder: true, Archive: true);
        await preferences.SaveAsync(originalSettings);
        await originalSettings.SetAsync(DownloadDefaults.LastFolderKey, lastFolder);

        var archive = await BackupFor(original).CreateBackupAsync(original.Paths.BackupsDirectory);
        var targetSettings = new SettingsService(destination);
        await new DownloadDefaults("other directory").SaveAsync(targetSettings);
        await targetSettings.SetAsync(DownloadDefaults.LastFolderKey, "different recent directory");
        var restore = BackupFor(destination);
        Assert.True((await restore.InspectAsync(archive)).IsValid);
        await restore.StageRestoreAsync(archive);
        Assert.Equal("other directory", (await DownloadDefaults.LoadAsync(targetSettings)).Folder);

        Assert.Equal(BackupRestoreOutcome.Completed, restore.ApplyPendingRestore());
        await new DatabaseInitializer(destination, NullLogger<DatabaseInitializer>.Instance).InitializeAsync();
        var settingsAfterRestart = new SettingsService(destination);
        var catalogAfterRestart = new PlaybackCatalog(http, settingsAfterRestart, new SecureSettingsService(settingsAfterRestart));
        var cards = await catalogAfterRestart.GetSourceCardsAsync();
        Assert.Equal(expectedOrder, cards.Take(3).Select(card => card.Id));
        Assert.Equal("https://site.example/", cards[0].Source.BuildBrowserLink("Example")?.AbsoluteUri);
        Assert.Equal("https://api.example/", cards[0].Source.ApiOrigin);
        Assert.True(cards[0].Source.IsPreset && cards[0].Source.AutoLoadEpisodes);
        Assert.False(cards.Single(card => card.BuiltIn?.Id == "Playback.Girigiri").Enabled);
        Assert.Equal(preferences, await DownloadDefaults.LoadAsync(settingsAfterRestart));
        Assert.Equal(lastFolder, await settingsAfterRestart.GetAsync(DownloadDefaults.LastFolderKey));
        Assert.Equal(BackupRestoreOutcome.None, restore.ApplyPendingRestore());
    }

    [Theory]
    [InlineData("Downloads")]
    [InlineData("Anime")]
    [InlineData("Database")]
    public async Task RestoringIntoAnEmptyLibraryFindsExistingEpisodesAtTheirOriginalPath(string parent)
    {
        using var library = new TestLibrary();
        using var fresh = new TestLibrary();
        int mediaId;
        await using (var context = library.CreateDbContext())
        {
            var media = new Media { MediaType = MediaType.Anime, Title = "Backup fixture" };
            context.Media.Add(media);
            await context.SaveChangesAsync();
            mediaId = media.Id;
        }

        var season = Directory.CreateDirectory(Path.Combine(library.DataDirectory, parent, "Fixture")).FullName;
        var episode = Directory.CreateDirectory(Path.Combine(season, "episode-001")).FullName;
        var mediaFile = Path.Combine(episode, "video.mp4");
        await File.WriteAllTextAsync(mediaFile, "offline media fixture");
        await File.WriteAllTextAsync(Path.Combine(episode, "episode.json"),
            """{"Title":"Episode one","Number":1,"FileName":"video.mp4"}""");
        await File.WriteAllTextAsync(season + ".zip", "season archive fixture");
        var pointers = Directory.CreateDirectory(Path.Combine(library.Paths.CacheDirectory, "OfflinePlayback")).FullName;
        var pointer = Path.Combine(pointers, $"{mediaId}.txt");
        await File.WriteAllTextAsync(pointer, Path.GetRelativePath(library.DataDirectory, season));

        var backup = BackupFor(library);
        var archive = await backup.CreateBackupAsync(library.Paths.BackupsDirectory);
        using (var zip = ZipFile.OpenRead(archive))
        {
            Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("Cache/", StringComparison.Ordinal)
                || entry.FullName.StartsWith("Downloads/", StringComparison.Ordinal)
                || entry.FullName.Contains("/Fixture/", StringComparison.Ordinal)
                || entry.FullName.EndsWith("/Fixture.zip", StringComparison.Ordinal)
                || entry.FullName.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase));
            var association = Assert.Single(zip.Entries, entry => entry.FullName == $"Database/OfflinePlayback/{mediaId}.txt");
            using var reader = new StreamReader(association.Open());
            Assert.Equal(season, await reader.ReadToEndAsync());
        }

        var newerFolder = Directory.CreateDirectory(Path.Combine(library.DataDirectory, "Newer download")).FullName;
        await OfflineDownloadFolders.SaveAsync(library.Paths, mediaId, newerFolder, CancellationToken.None);
        await backup.StageRestoreAsync(archive);
        Assert.Equal(BackupRestoreOutcome.Completed, backup.ApplyPendingRestore());
        Assert.Equal(season, (await CacheFor(library).LoadAsync(mediaId)).Folder);
        Assert.Equal("offline media fixture", await File.ReadAllTextAsync(mediaFile));
        Assert.Equal("season archive fixture", await File.ReadAllTextAsync(season + ".zip"));

        await BackupFor(fresh).RestoreAsync(archive);
        var restored = await CacheFor(fresh).LoadAsync(mediaId);
        Assert.Equal(season, restored.Folder);
        Assert.Equal(mediaFile, Assert.Single(restored.Episodes).Path);
        Assert.False(Directory.Exists(Path.Combine(fresh.DataDirectory, parent, "Fixture")));
    }

    [Fact]
    public async Task LegacyBackupKeepsLocalAssociationsForTheSameWorksOnly()
    {
        using var original = new TestLibrary();
        using var fresh = new TestLibrary();
        await using (var db = original.CreateDbContext())
        {
            db.Media.AddRange(
                new Media { Id = 1, Title = "Same work", CreatedAt = new DateTime(2026, 12, 1) },
                new Media { Id = 2, Title = "Earlier work", CreatedAt = new DateTime(2026, 12, 2) });
            await db.SaveChangesAsync();
        }

        var backup = BackupFor(original);
        var archive = await backup.CreateBackupAsync(original.Paths.BackupsDirectory);
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
        {
            var entry = zip.GetEntry("backup-manifest.json")!;
            BackupManifest? manifest;
            using (var source = entry.Open())
            {
                manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(source);
            }
            entry.Delete();
            foreach (var link in zip.Entries.Where(item => item.FullName.StartsWith("Database/OfflinePlayback/", StringComparison.Ordinal)).ToArray())
            {
                link.Delete();
            }
            manifest!.FormatVersion = 1;
            await using var legacyManifest = zip.CreateEntry("backup-manifest.json").Open();
            await JsonSerializer.SerializeAsync(legacyManifest, manifest);
        }

        await using (var db = original.CreateDbContext())
        {
            var replacement = await db.Media.FindAsync(2);
            replacement!.Title = "Different work";
            replacement.CreatedAt = new DateTime(2026, 12, 3);
            await db.SaveChangesAsync();
        }
        var links = Directory.CreateDirectory(Path.Combine(original.Paths.CacheDirectory, "OfflinePlayback")).FullName;
        var matching = Directory.CreateDirectory(Path.Combine(original.DataDirectory, "Matching download")).FullName;
        var unrelated = Directory.CreateDirectory(Path.Combine(original.DataDirectory, "Unrelated download")).FullName;
        await File.WriteAllTextAsync(Path.Combine(links, "1.txt"), matching);
        await File.WriteAllTextAsync(Path.Combine(links, "2.txt"), unrelated);

        await backup.RestoreAsync(archive);
        Assert.Equal(matching, (await CacheFor(original).LoadAsync(1)).Folder);
        Assert.Null((await CacheFor(original).LoadAsync(2)).Folder);
        Assert.True(Directory.Exists(unrelated));

        await BackupFor(fresh).RestoreAsync(archive);
        Assert.Null((await CacheFor(fresh).LoadAsync(1)).Folder);
    }

    [Fact]
    public async Task InterruptedRestoreReturnsProtectedDownloadsWithTheOriginalLibrary()
    {
        using var library = new TestLibrary();
        await using (var db = library.CreateDbContext())
        {
            db.Media.Add(new Media { Id = 1, Title = "Playback fixture" });
            await db.SaveChangesAsync();
        }
        var season = Directory.CreateDirectory(Path.Combine(library.DataDirectory, "Anime", "Local download")).FullName;
        await File.WriteAllTextAsync(Path.Combine(season, "video.mp4"), "untouched");
        await OfflineDownloadFolders.SaveAsync(library.Paths, 1, season, CancellationToken.None);

        var service = BackupFor(library);
        var archive = await service.CreateBackupAsync(library.Paths.BackupsDirectory);
        await service.StageRestoreAsync(archive);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        var pending = Path.Combine(library.DataDirectory, ".anivault-restore");
        await File.WriteAllTextAsync(Path.Combine(pending, "applying"), "1");
        foreach (var folder in new[] { "Database", "Anime" })
        {
            Directory.Move(Path.Combine(library.DataDirectory, folder), Path.Combine(pending, "original", folder));
            Directory.Move(Path.Combine(pending, "incoming", folder), Path.Combine(library.DataDirectory, folder));
        }
        // Startup was interrupted after the protected download had been returned to the new artwork tree.
        Directory.Move(Path.Combine(pending, "original", "Anime", "Local download"), season);

        Assert.Equal(BackupRestoreOutcome.RolledBack, service.ApplyPendingRestore());
        Assert.Equal(season, (await CacheFor(library).LoadAsync(1)).Folder);
        Assert.Equal("untouched", await File.ReadAllTextAsync(Path.Combine(season, "video.mp4")));
    }

    [Fact]
    public async Task BackupWithANonlocalOfflineAssociationDoesNotStage()
    {
        using var library = new TestLibrary();
        await using (var db = library.CreateDbContext())
        {
            db.Media.Add(new Media { Id = 1, Title = "Playback fixture" });
            await db.SaveChangesAsync();
        }
        var service = BackupFor(library);
        var archive = await service.CreateBackupAsync(library.Paths.BackupsDirectory);
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Update))
        {
            await using var writer = new StreamWriter(zip.CreateEntry("Database/OfflinePlayback/1.txt").Open());
            await writer.WriteAsync("""..\download-directory""");
        }
        await Assert.ThrowsAsync<InvalidDataException>(() => service.StageRestoreAsync(archive));
        Assert.Equal(BackupRestoreOutcome.None, service.ApplyPendingRestore());
        await using var dbAfter = library.CreateDbContext();
        Assert.Equal("Playback fixture", (await dbAfter.Media.SingleAsync()).Title);
    }

    private static BackupService BackupFor(TestLibrary library)
        => new(library.Paths, library, NullLogger<BackupService>.Instance);

    private static PlaybackCache CacheFor(TestLibrary library)
    {
        var settings = new SettingsService(library);
        var http = new FakeHttpClientFactory();
        return new PlaybackCache(library.Paths, new PlaybackCatalog(http, settings, new SecureSettingsService(settings)), http);
    }
}
