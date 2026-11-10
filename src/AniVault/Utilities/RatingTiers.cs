using AniVault.Models;

namespace AniVault.Utilities;

/// <summary>
/// Maps a personal rating to its tier (神作 / 佳作 / 优秀 …). Derived on the fly from
/// <see cref="Media.MyRating"/> — never stored, so it can never disagree with the score.
/// </summary>
public static class RatingTiers
{
    /// <summary>
    /// The tier for <paramref name="rating"/>, or null when there is no rating (null or 0 — the
    /// app treats 0 as "not rated", like the rating badge does).
    /// The score is rounded to one decimal first, exactly as it is displayed, so a card that
    /// reads "★ 9.0" is never labelled with the tier below it (8.96 → 9.0 → 佳作).
    /// </summary>
    public static RatingTier? For(double? rating)
    {
        if (rating is not { } value || value <= 0)
        {
            return null;
        }

        return System.Math.Round(value, 1, System.MidpointRounding.AwayFromZero) switch
        {
            >= 10 => RatingTier.Masterpiece,
            >= 9 => RatingTier.Superb,
            >= 8 => RatingTier.Great,
            >= 7 => RatingTier.Good,
            >= 6 => RatingTier.Decent,
            >= 5 => RatingTier.Mediocre,
            >= 3 => RatingTier.Poor,
            _ => RatingTier.Bad,
        };
    }

    /// <summary>The localized tier label for <paramref name="rating"/>, or an empty string.</summary>
    public static string LabelFor(double? rating)
        => For(rating) is { } tier ? EnumDisplay.Label(tier) : string.Empty;
}
