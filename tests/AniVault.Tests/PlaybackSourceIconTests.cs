using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AniVault.Playback;
using AniVault.Services;
using AniVault.Services.Backup;
using AniVault.ViewModels;
using Microsoft.Extensions.Logging.Abstractions;

namespace AniVault.Tests;

public sealed class PlaybackSourceIconTests
{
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
        Assert.Null(builtIn.Icon.Image);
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
        var fallback = viewer.VisibleCards.Single(row => row.Card.BuiltIn?.Id == "Playback.Girigiri").Icon;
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

    private static (PlaybackSettingsViewModel Viewer, PlaybackCatalog Catalog, FilePicker Dialogs) OpenSettings(TestLibrary library)
    {
        var settings = new SettingsService(library);
        var catalog = new PlaybackCatalog(new FakeHttpClientFactory(), settings, new SecureSettingsService(settings));
        var dialogs = new FilePicker();
        return (new PlaybackSettingsViewModel(catalog, dialogs, new LocalizationService(settings),
            NullLogger<PlaybackSettingsViewModel>.Instance), catalog, dialogs);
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
