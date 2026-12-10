using System.IO;
using System.IO.Compression;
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

    [Fact]
    public async Task RestoringInPlaceKeepsLocalEpisodeDirectoryOutsideTheArchive()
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

        var season = Directory.CreateDirectory(Path.Combine(library.DataDirectory, "Downloads", "Fixture")).FullName;
        var episode = Directory.CreateDirectory(Path.Combine(season, "episode-001")).FullName;
        var mediaFile = Path.Combine(episode, "sample.mp4");
        await File.WriteAllTextAsync(mediaFile, "offline media fixture");
        var pointers = Directory.CreateDirectory(Path.Combine(library.Paths.CacheDirectory, "OfflinePlayback")).FullName;
        var pointer = Path.Combine(pointers, $"{mediaId}.txt");
        await File.WriteAllTextAsync(pointer, Path.GetRelativePath(library.DataDirectory, season));

        var backup = BackupFor(library);
        var archive = await backup.CreateBackupAsync(library.Paths.BackupsDirectory);
        using (var zip = ZipFile.OpenRead(archive))
        {
            Assert.DoesNotContain(zip.Entries, entry => entry.FullName.StartsWith("Cache/", StringComparison.Ordinal)
                || entry.FullName.StartsWith("Downloads/", StringComparison.Ordinal));
        }

        await backup.StageRestoreAsync(archive);
        Assert.Equal(BackupRestoreOutcome.Completed, backup.ApplyPendingRestore());
        Assert.Equal(season, (await CacheFor(library).LoadAsync(mediaId)).Folder);
        Assert.Equal("offline media fixture", await File.ReadAllTextAsync(mediaFile));

        await BackupFor(fresh).RestoreAsync(archive);
        var restoredWithoutLocalFiles = await CacheFor(fresh).LoadAsync(mediaId);
        Assert.Null(restoredWithoutLocalFiles.Folder);
        Assert.Empty(restoredWithoutLocalFiles.Episodes);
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
