using System.Net;
using System.Net.Http;
using AniVault.Metadata;
using AniVault.Models;
using AniVault.Playback;
using AniVault.Services;
using AniVault.Services.Backup;
using AniVault.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace AniVault.Tests;

public sealed class AnimeFlowDirectoryTests
{
    private const string RawDirectory = "https://raw.githubusercontent.com/openAnimeFlow/animeFlow-assets/main/plugins/";

    [Fact]
    public async Task PreviewIsReadOnlyAndOnlyCheckedBrowserSourcesAreImported()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        await settings.SetAsync(SettingKeys.OnlineSearchEnabled, "true");
        var requested = new List<string>();
        var http = new FakeHttpClientFactory()
            .OnRequest(RawDirectory, request =>
            {
                var file = request.RequestUri!.Segments[^1];
                requested.Add(file);
                return file switch
                {
                    "index.json" => """
                        [
                          {"name":"AGE","version":"2.0","path":"age.json"},
                          {"name":"New source","path":"new.json"},
                          {"name":"Same website","path":"same.json"},
                          {"name":"Existing feed domain","path":"feed.json"},
                          {"name":"Another new source","path":"other.json"},
                          {"name":"Unusable","path":"unsafe.json"},
                          {"name":"Repeated row","path":"new.json"},
                          {"name":"Out of directory","path":"../other.json"}
                        ]
                        """,
                    "new.json" => """{"baseUrl":"https://www.new.example/","iconUrl":"https://never.example/icon","searchUrl":"https://never.example/search"}""",
                    "same.json" => """{"baseUrl":"https://new.example/alternate"}""",
                    "feed.json" => """{"baseUrl":"https://www.user0.example/"}""",
                    "other.json" => """{"baseUrl":"https://other.example/"}""",
                    "unsafe.json" => """{"baseUrl":"https://127.0.0.1/"}""",
                    _ => throw new InvalidOperationException("Unexpected directory request."),
                };
            })
            .OnRequest("https://", _ => throw new InvalidOperationException("Preview and import must not contact source websites."));
        var secrets = new SecureSettingsService(settings);
        var catalog = new PlaybackCatalog(http, settings, secrets);
        await catalog.SaveCustomSourcesAsync(Enumerable.Range(0, 8).Select(number =>
            new CustomPlaybackSource($"Existing {number}", $"https://user{number}.example/?q={{title}}")).ToArray());
        Assert.True(await catalog.SaveBuiltInSourceAsync("Playback.Age", new("https://my-age.example/", Disabled: true, IconPng: "saved-icon")));

        var vm = new PlaybackSettingsViewModel(catalog, new DialogService(), new LocalizationService(settings),
            NullLogger<PlaybackSettingsViewModel>.Instance, new SourceIconDownloadService(http, settings));
        await vm.LoadAsync();
        Assert.Empty(requested);
        await vm.ReadAnimeFlowCommand.ExecuteAsync(null);
        Assert.Equal(new[] { "index.json", "new.json", "same.json", "feed.json", "other.json", "unsafe.json" }, requested);
        Assert.Equal(6, vm.AnimeFlowRows.Count);
        Assert.All(vm.AnimeFlowRows, row => Assert.False(row.IsSelected));
        Assert.False(vm.ImportAnimeFlowCommand.CanExecute(null));
        Assert.Equal(new[] { "new.json", "other.json" }, vm.AnimeFlowRows.Where(row => row.CanSelect).Select(row => row.Entry.Key));
        Assert.Equal("https://my-age.example/", vm.AnimeFlowRows[0].Entry.Website!.AbsoluteUri);
        Assert.DoesNotContain(await catalog.GetSourceCardsAsync(), card => card.AnimeFlowKey is not null);

        vm.AnimeFlowRows.Single(row => row.Entry.Key == "new.json").IsSelected = true;
        Assert.True(vm.ImportAnimeFlowCommand.CanExecute(null));
        await vm.ImportAnimeFlowCommand.ExecuteAsync(null);
        Assert.Equal(6, requested.Count);
        var restarted = new PlaybackCatalog(http, settings, secrets);
        var cards = await restarted.GetSourceCardsAsync();
        var imported = Assert.Single(cards, card => card.AnimeFlowKey is not null);
        Assert.Equal("new.json", imported.AnimeFlowKey);
        Assert.Equal("https://www.new.example/", imported.Source.BrowserAddressTemplate);
        Assert.True(imported.Source.IsBrowserOnly);
        Assert.False(imported.Source.IsPreset);
        Assert.False(imported.Source.AutoLoadEpisodes);
        Assert.Null(imported.IconPng);
        Assert.Equal(8, (await restarted.GetCustomSourcesAsync()).Count);
        var age = cards.Single(card => card.BuiltIn?.Id == "Playback.Age");
        Assert.Equal("saved-icon", age.IconPng);
        Assert.False(age.Enabled);
        Assert.Equal(0, await restarted.ImportAnimeFlowAsync([vm.AnimeFlowRows.Single(row => row.Entry.Key == "new.json").Entry]));

        using var restored = new TestLibrary();
        var backup = await new BackupService(library.Paths, library, NullLogger<BackupService>.Instance)
            .CreateBackupAsync(library.Paths.BackupsDirectory);
        await new BackupService(restored.Paths, restored, NullLogger<BackupService>.Instance).RestoreAsync(backup);
        var restoredSettings = new SettingsService(restored);
        var restoredCards = await new PlaybackCatalog(http, restoredSettings, new SecureSettingsService(restoredSettings)).GetSourceCardsAsync();
        Assert.Equal(imported, Assert.Single(restoredCards, card => card.AnimeFlowKey is not null));
    }

    [Fact]
    public async Task DirectoryRequiresOptInAndStopsReadingDetailsAfterRateLimiting()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        await settings.SetAsync(SettingKeys.OnlineSearchEnabled, "false");
        var requested = new List<string>();
        var http = new FakeHttpClientFactory().OnResponse(RawDirectory, request =>
        {
            var file = request.RequestUri!.Segments[^1];
            requested.Add(file);
            return file switch
            {
                "index.json" => new(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        [{"path":"age.json","name":"AGE"}, {"path":"limited.json","name":"First"},
                         {"path":"after.json","name":"After the limit"}]
                        """),
                },
                "limited.json" => new(HttpStatusCode.TooManyRequests),
                _ => throw new InvalidOperationException("No further details should be requested after a limit."),
            };
        });
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        Assert.False((await catalog.PreviewAnimeFlowAsync(CancellationToken.None)).Enabled);
        Assert.Empty(requested);
        await settings.SetAsync(SettingKeys.OnlineSearchEnabled, "true");
        var preview = await catalog.PreviewAnimeFlowAsync(CancellationToken.None);
        Assert.True(preview.Partial);
        Assert.Equal(new[] { "index.json", "limited.json" }, requested);
        Assert.Equal(new[] { AnimeFlowEntryStatus.Existing, AnimeFlowEntryStatus.Unavailable, AnimeFlowEntryStatus.Unavailable },
            preview.Entries.Select(row => row.Status));
    }

    [Fact]
    public async Task ConcurrentImportsDeduplicateAndImportedEditsStayBrowserOnly()
    {
        using var db = new TestDatabase();
        var settings = new SettingsService(db);
        var catalog = new PlaybackCatalog(new FakeHttpClientFactory(), settings, new SecureSettingsService(settings));
        var entry = new AnimeFlowDirectoryEntry("fixture.json", "Fixture", "", new Uri("https://new.example/"));
        var results = await Task.WhenAll(catalog.ImportAnimeFlowAsync([entry]), catalog.ImportAnimeFlowAsync([entry]));
        Assert.Equal(new[] { 0, 1 }, results.Order());
        var edit = new CustomPlaybackSource("Renamed", "https://mirror.example/", IsPreset: true, AutoLoadEpisodes: true, IconPng: "icon");
        Assert.True(await catalog.SaveAnimeFlowSourceAsync(entry.Key, edit));
        var edited = Assert.Single(await catalog.GetSourceCardsAsync(), card => card.AnimeFlowKey == entry.Key);
        Assert.Equal("Renamed", edited.Source.Name);
        Assert.True(edited.Source.IsBrowserOnly);
        Assert.False(edited.Source.IsPreset);
        Assert.False(edited.Source.AutoLoadEpisodes);
        Assert.Equal("icon", edited.IconPng);
        await catalog.RemoveAnimeFlowSourceAsync(entry.Key);
        Assert.DoesNotContain(await catalog.GetSourceCardsAsync(), card => card.AnimeFlowKey == entry.Key);
    }
}
