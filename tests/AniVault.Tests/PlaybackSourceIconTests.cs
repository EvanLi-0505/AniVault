using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AniVault.Metadata;
using AniVault.Models;
using AniVault.Playback;
using AniVault.Services;
using AniVault.Services.Backup;
using AniVault.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace AniVault.Tests;

public sealed class PlaybackSourceIconTests
{
    [Fact]
    public async Task BuiltInIconsDisplayOfflineAndRemainDefaultsInTheEditor()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        await settings.SetAsync(SettingKeys.OnlineSearchEnabled, "false");
        var requests = 0;
        var http = new FakeHttpClientFactory().OnResponse("https://", _ =>
        {
            requests++;
            return new HttpResponseMessage(HttpStatusCode.BadRequest);
        });
        var (viewer, catalog, _) = OpenSettings(library, http);
        await viewer.LoadAsync();

        string[] bundled = ["Playback.Xifan", "Playback.Girigiri", "Playback.Sakura", "Playback.SakuraOne",
            "Playback.Fengche", "Playback.Jibi", "Playback.Senzhiwu", "Playback.Age"];
        foreach (var id in bundled)
        {
            var card = viewer.VisibleCards.Single(row => row.Card.BuiltIn?.Id == id);
            Assert.NotNull(card.Icon.Image);
            Assert.Null(card.Card.IconPng);
            viewer.OpenEditorCommand.Execute(card);
            Assert.Same(card.Icon.Image, viewer.EditIcon.Image);
            Assert.False(viewer.HasDraftIcon);
            await viewer.SaveEditorCommand.ExecuteAsync(null);
            Assert.Null((await catalog.GetBuiltInSourcesAsync()).Single(source => source.Id == id).IconPng);
        }
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task SuggestedIconOnlyFetchesOnCommandAndOnlyPersistsOnSave()
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        await settings.SetAsync(SettingKeys.OnlineSearchEnabled, "false");
        var image = await File.ReadAllBytesAsync(WriteJpeg(library.DataDirectory));
        var requests = 0;
        var http = new FakeHttpClientFactory().OnResponse("https://ani.girigirilove.com/brand/icon.png", request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            requests++;
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(image) };
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
            return response;
        });
        var (viewer, catalog, _) = OpenSettings(library, http);
        await viewer.LoadAsync();
        var source = viewer.VisibleCards.Single(row => row.Card.BuiltIn?.Id == "Playback.Girigiri");
        viewer.OpenEditorCommand.Execute(source);
        Assert.Equal("https://ani.girigirilove.com/brand/icon.png", viewer.ReferenceIconUrl);
        Assert.Equal(0, requests);
        await viewer.DownloadReferenceIconCommand.ExecuteAsync(null);
        Assert.Equal(0, requests);

        await settings.SetAsync(SettingKeys.OnlineSearchEnabled, "true");
        await viewer.DownloadReferenceIconCommand.ExecuteAsync(null);
        Assert.Equal(1, requests);
        Assert.NotNull(viewer.EditIcon.Image);
        Assert.Null((await catalog.GetBuiltInSourcesAsync()).Single(item => item.Id == "Playback.Girigiri").IconPng);
        await viewer.SaveEditorCommand.ExecuteAsync(null);
        await settings.SetAsync(SettingKeys.OnlineSearchEnabled, "false");
        var reopened = OpenSettings(library).Viewer;
        await reopened.LoadAsync();
        Assert.NotNull(reopened.VisibleCards.Single(row => row.Card.BuiltIn?.Id == "Playback.Girigiri").Icon.Image);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task ReferenceSearchOnlyChangesTheSelectedBrowserEntryOnSave()
    {
        using var library = new TestLibrary();
        var (viewer, catalog, _) = OpenSettings(library);
        await catalog.SaveBuiltInSourceAsync("Playback.AkiAnime", new("https://custom.example/"));
        await viewer.LoadAsync();
        viewer.OpenEditorCommand.Execute(viewer.VisibleCards.Single(row => row.Card.BuiltIn?.Id == "Playback.AkiAnime"));
        Assert.Equal("https://custom.example/", viewer.SiteAddress);
        viewer.UseReferenceSearchCommand.Execute(null);
        Assert.Equal("https://www.akianime.cc/bgmsearch/-------------.html?wd={title}", viewer.SiteAddress);
        Assert.Equal("custom.example", (await catalog.GetSourcesAsync()).Single(item => item.NameKey == "Playback.AkiAnime").BuildBrowserLink("86")!.Host);
        await viewer.SaveEditorCommand.ExecuteAsync(null);
        var applied = (await catalog.GetSourcesAsync()).Single(item => item.NameKey == "Playback.AkiAnime");
        Assert.True(applied.IsBrowserOnly);
        Assert.False(applied.IsPreset || applied.AutoLoadEpisodes);
        Assert.Equal("https://www.akianime.cc/bgmsearch/-------------.html?wd=%E7%95%AA%26%3F", applied.BuildBrowserLink("番&?")!.AbsoluteUri);
    }

    [Theory]
    [InlineData(302, "image/png", 10)]
    [InlineData(200, "text/html", 10)]
    [InlineData(200, "image/png", 524289)]
    public async Task SuggestedIconRejectsRedirectsHtmlAndOversizedBodies(int status, string mediaType, int size)
    {
        using var library = new TestLibrary();
        var settings = new SettingsService(library);
        await settings.SetAsync(SettingKeys.OnlineSearchEnabled, "true");
        var requests = 0;
        var http = new FakeHttpClientFactory().OnResponse("https://next.xifanacg.com/favicon.ico", _ =>
        {
            requests++;
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent(new byte[size]) };
            response.Headers.Location = new Uri("https://other.example/");
            response.Content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
            return response;
        });
        Assert.Null(await new SourceIconDownloadService(http, settings).DownloadAsync("Playback.Xifan", CancellationToken.None));
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task LocalIconsSurviveReloadAndRestoreWithoutTheirInputFile()
    {
        using var original = new TestLibrary();
        using var destination = new TestLibrary();
        var (viewer, catalog, dialogs) = OpenSettings(original);
        await catalog.SaveCustomSourcesAsync([new("番剧示例", "https://example.com/", BrowserOnly: true)]);
        var imagePath = WriteJpeg(original.DataDirectory);
        await viewer.LoadAsync();
        var builtIn = viewer.VisibleCards.Single(row => row.Card.BuiltIn?.Id == "Playback.Xifan");
        var custom = viewer.VisibleCards.Single(row => row.Card.Custom is not null);
        var defaultIcon = Assert.IsAssignableFrom<BitmapSource>(builtIn.Icon.Image);
        Assert.Equal("番", custom.Icon.Initial);

        dialogs.FilePath = imagePath;
        foreach (var source in new[] { builtIn, custom })
        {
            viewer.OpenEditorCommand.Execute(source);
            await viewer.ChooseIconCommand.ExecuteAsync(null);
            var preview = Assert.IsAssignableFrom<BitmapSource>(viewer.EditIcon.Image);
            Assert.Equal(96, preview.PixelWidth);
            Assert.Equal(48, preview.PixelHeight);
            await viewer.SaveEditorCommand.ExecuteAsync(null);
        }

        File.Delete(imagePath);
        var restarted = OpenSettings(original).Viewer;
        await restarted.LoadAsync();
        AssertIconsRestored(restarted);
        await restarted.RemoveCardCommand.ExecuteAsync(restarted.VisibleCards.Single(row => row.Card.BuiltIn?.Id == "Playback.Xifan"));
        var hidden = Assert.Single(restarted.HiddenCards);
        Assert.NotNull(hidden.Icon.Image);
        await restarted.RestoreCardCommand.ExecuteAsync(hidden);

        var archive = await BackupFor(original).CreateBackupAsync(original.Paths.BackupsDirectory);
        await BackupFor(destination).RestoreAsync(archive);
        var restored = OpenSettings(destination).Viewer;
        await restored.LoadAsync();
        AssertIconsRestored(restored);
        var restoredBuiltIn = restored.VisibleCards.Single(row => row.Card.BuiltIn?.Id == "Playback.Xifan");
        Assert.NotSame(defaultIcon, restoredBuiltIn.Icon.Image);
        restored.OpenEditorCommand.Execute(restoredBuiltIn);
        restored.ClearIconCommand.Execute(null);
        Assert.Same(defaultIcon, restored.EditIcon.Image);
        Assert.False(restored.HasDraftIcon);
        await restored.SaveEditorCommand.ExecuteAsync(null);
        Assert.Same(defaultIcon, restored.VisibleCards.Single(row => row.Card.BuiltIn?.Id == "Playback.Xifan").Icon.Image);
    }

    [Fact]
    public async Task InvalidFileKeepsTheIconAndClearOnlyTakesEffectOnSave()
    {
        using var library = new TestLibrary();
        var (viewer, catalog, dialogs) = OpenSettings(library);
        await catalog.SaveCustomSourcesAsync([new("Custom source", "https://example.com/", BrowserOnly: true)]);
        await viewer.LoadAsync();
        viewer.OpenEditorCommand.Execute(Assert.Single(viewer.VisibleCards, row => row.Card.Custom is not null));
        dialogs.FilePath = WriteJpeg(library.DataDirectory);
        await viewer.ChooseIconCommand.ExecuteAsync(null);
        await viewer.SaveEditorCommand.ExecuteAsync(null);

        viewer.OpenEditorCommand.Execute(Assert.Single(viewer.VisibleCards, row => row.Card.Custom is not null));
        dialogs.FilePath = Path.Combine(library.DataDirectory, "invalid.png");
        await File.WriteAllTextAsync(dialogs.FilePath, "not an image");
        await viewer.ChooseIconCommand.ExecuteAsync(null);
        Assert.NotNull(viewer.EditMessage);
        Assert.NotNull(viewer.EditIcon.Image);
        viewer.ClearIconCommand.Execute(null);
        Assert.Null(viewer.EditIcon.Image);
        viewer.CloseEditorCommand.Execute(null);
        Assert.NotNull(Assert.Single(viewer.VisibleCards, row => row.Card.Custom is not null).Icon.Image);

        viewer.OpenEditorCommand.Execute(Assert.Single(viewer.VisibleCards, row => row.Card.Custom is not null));
        viewer.ClearIconCommand.Execute(null);
        await viewer.SaveEditorCommand.ExecuteAsync(null);
        Assert.Null(Assert.Single(await catalog.GetCustomSourcesAsync()).IconPng);
        var card = Assert.Single(viewer.VisibleCards, row => row.Card.Custom is not null);
        Assert.Equal("C", card.Icon.Initial);
        Assert.Null(card.Icon.Image);
    }

    private static void AssertIconsRestored(PlaybackSettingsViewModel viewer)
    {
        Assert.NotNull(viewer.VisibleCards.Single(row => row.Card.BuiltIn?.Id == "Playback.Xifan").Icon.Image);
        Assert.NotNull(viewer.VisibleCards.Single(row => row.Card.Custom is not null).Icon.Image);
        var fallback = viewer.VisibleCards.Single(row => row.Card.BuiltIn?.Id == "Playback.AnimeSeven").Icon;
        Assert.False(string.IsNullOrEmpty(fallback.Initial));
        Assert.Null(fallback.Image);
    }

    private static string WriteJpeg(string directory)
    {
        const int width = 240;
        const int height = 120;
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null,
            new byte[width * height * 3], width * 3);
        var encoder = new JpegBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        var path = Path.Combine(directory, "fixture.jpg");
        using var stream = File.Create(path);
        encoder.Save(stream);
        return path;
    }

    private static (PlaybackSettingsViewModel Viewer, PlaybackCatalog Catalog, FilePicker Dialogs) OpenSettings(TestLibrary library,
        FakeHttpClientFactory? http = null)
    {
        var settings = new SettingsService(library);
        http ??= new FakeHttpClientFactory();
        var catalog = new PlaybackCatalog(http, settings, new SecureSettingsService(settings));
        var dialogs = new FilePicker();
        return (new PlaybackSettingsViewModel(catalog, dialogs, new LocalizationService(settings),
            NullLogger<PlaybackSettingsViewModel>.Instance, new SourceIconDownloadService(http, settings)), catalog, dialogs);
    }

    private static BackupService BackupFor(TestLibrary library)
        => new(library.Paths, library, NullLogger<BackupService>.Instance);

    private sealed class FilePicker : IDialogService
    {
        public string? FilePath { get; set; }
        public string? PickFile(string title, string filter) => FilePath;
        public string? PickFolder(string title, string? initialDirectory = null) => throw new NotSupportedException();
        public string? PickSaveFile(string title, string filter, string defaultFileName) => throw new NotSupportedException();
        public void ShowInfo(string message, string title = "AniVault") => throw new NotSupportedException();
        public void ShowWarning(string message, string title = "AniVault") => throw new NotSupportedException();
        public void ShowError(string message, string title = "AniVault") => throw new NotSupportedException();
        public bool Confirm(string message, string title = "AniVault") => throw new NotSupportedException();
        public string? Prompt(string title, string message, string? initialValue = null) => throw new NotSupportedException();
        public DialogChoice AskThreeWay(string message, string title, string primaryLabel, string secondaryLabel)
            => throw new NotSupportedException();
    }
}
