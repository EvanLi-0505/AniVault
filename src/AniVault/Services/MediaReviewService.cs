using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AniVault.Data;
using Microsoft.EntityFrameworkCore;

namespace AniVault.Services;

public sealed record MediaReview(int MediaId, string Title, double? Rating, bool IsFavorite, bool IsLiked, string? Text);

public interface IMediaReviewService
{
    Task<MediaReview?> GetAsync(int mediaId);
    Task<bool> SaveAsync(int mediaId, string text);
    Task<string> ImportAsync(string path);
    Task ExportAsync(string path, MediaReview review);
}

public sealed class MediaReviewService(IDbContextFactory<AppDbContext> contexts, ILocalizationService loc) : IMediaReviewService
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public async Task<MediaReview?> GetAsync(int mediaId)
    {
        await using var db = await contexts.CreateDbContextAsync();
        return await db.Media.Where(m => m.Id == mediaId)
            .Select(m => new MediaReview(m.Id, m.Title, m.MyRating, m.IsFavorite, m.IsLiked, m.Review))
            .SingleOrDefaultAsync();
    }

    public async Task<bool> SaveAsync(int mediaId, string text)
    {
        await using var db = await contexts.CreateDbContextAsync();
        var review = text.Length == 0 ? null : text;
        var updated = await db.Media.Where(m => m.Id == mediaId)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.Review, review));
        return updated > 0;
    }

    public async Task<string> ImportAsync(string path)
    {
        var text = Utf8.GetString(await File.ReadAllBytesAsync(path));
        return text.StartsWith('\uFEFF') ? text[1..] : text;
    }

    public async Task ExportAsync(string path, MediaReview review)
    {
        var markdown = Path.GetExtension(path).Equals(".md", StringComparison.OrdinalIgnoreCase);
        var title = review.Title.ReplaceLineEndings(" ");
        var rating = review.Rating is > 0
            ? $"{review.Rating.Value.ToString("0.#", CultureInfo.CurrentCulture)} / 10"
            : loc.Text("Review.Unrated");
        var summary = new[]
        {
            loc.Format("Review.ExportRating", rating),
            loc.Format("Review.ExportFavorite", loc.Text(review.IsFavorite ? "Review.Yes" : "Common.No")),
            loc.Format("Review.ExportLiked", loc.Text(review.IsLiked ? "Review.Yes" : "Common.No")),
        };

        var document = new StringBuilder().AppendLine(markdown ? "# " + EscapeMarkdown(title) : title).AppendLine();
        foreach (var line in summary)
        {
            document.AppendLine(markdown ? "- " + line : line);
        }
        document.AppendLine().Append(markdown ? "## " : "").AppendLine(loc.Text("Review.Title"))
            .AppendLine().Append(review.Text);

        var target = Path.GetFullPath(path);
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".anivault-review-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, document.ToString(), Utf8);
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static string EscapeMarkdown(string title)
    {
        var escaped = new StringBuilder();
        foreach (var character in title)
        {
            if ("\\`*_{}[]<>#&".Contains(character))
            {
                escaped.Append('\\');
            }
            escaped.Append(character);
        }
        return escaped.ToString();
    }
}
