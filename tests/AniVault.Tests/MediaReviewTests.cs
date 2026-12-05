using System.IO;
using System.Text;
using AniVault.Models;
using AniVault.Services;

namespace AniVault.Tests;

public class MediaReviewTests
{
    [Fact]
    public async Task Saves_Review_Without_Changing_Notes_And_Keeps_It_When_An_Older_Edit_Is_Saved()
    {
        using var database = new TestDatabase();
        var media = new MediaService(database);
        var reviews = CreateService(database);
        var title = await media.CreateAsync(new Media { Title = "星空", Notes = "旧备注", MyRating = 8, IsLiked = true });
        const string text = "## 感想\n\n**画面很好** 🌟\n";

        Assert.Null((await reviews.GetAsync(title.Id))!.Text);
        Assert.True(await reviews.SaveAsync(title.Id, text));
        var afterReview = (await media.GetByIdAsync(title.Id))!;
        Assert.Equal("旧备注", afterReview.Notes);
        Assert.Equal(8, afterReview.MyRating);
        Assert.True(afterReview.IsLiked);
        Assert.Equal(0, DateTime.Compare(title.UpdatedAt, afterReview.UpdatedAt));

        title.Notes = "更新后的备注";
        await media.UpdateAsync(title);
        Assert.Equal(text, (await CreateService(database).GetAsync(title.Id))!.Text);
        Assert.Equal("更新后的备注", (await media.GetByIdAsync(title.Id))!.Notes);

        await media.DeleteAsync(title.Id);
        Assert.False(await reviews.SaveAsync(title.Id, text));
    }

    [Theory]
    [InlineData(".md", "# 星火 \\[新章\\]")]
    [InlineData(".txt", "星火 [新章]")]
    public async Task Exports_UTF8_Title_Score_Both_Marks_And_Original_Review(string extension, string heading)
    {
        using var database = new TestDatabase();
        var reviews = CreateService(database);
        var path = Path.Combine(Path.GetTempPath(), $"anivault-review-{Guid.NewGuid():N}{extension}");
        const string text = "## 第二章\n\n**值得重看** 🌟";

        try
        {
            await File.WriteAllTextAsync(path, "Old content");
            await reviews.ExportAsync(path, new MediaReview(1, "星火 [新章]", 9, false, true, text));
            var exported = new UTF8Encoding(false, true).GetString(await File.ReadAllBytesAsync(path));
            Assert.StartsWith(heading, exported);
            Assert.Contains("My rating: 9 / 10", exported);
            Assert.Contains("Favorite: No", exported);
            Assert.Contains("Liked: Yes", exported);
            Assert.EndsWith(text, exported);
            Assert.DoesNotContain("Old content", exported);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Imports_UTF8_With_BOM_And_Rejects_Invalid_UTF8()
    {
        using var database = new TestDatabase();
        var reviews = CreateService(database);
        var path = Path.Combine(Path.GetTempPath(), $"anivault-review-{Guid.NewGuid():N}.md");
        const string text = "日文「テスト」\r\n中文";
        try
        {
            await File.WriteAllTextAsync(path, text, new UTF8Encoding(true));
            Assert.Equal(text, await reviews.ImportAsync(path));
            await File.WriteAllBytesAsync(path, [0xFF, 0xFE, 0x00]);
            await Assert.ThrowsAsync<DecoderFallbackException>(() => reviews.ImportAsync(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static MediaReviewService CreateService(TestDatabase database)
        => new(database, new LocalizationService(new SettingsService(database)));
}
