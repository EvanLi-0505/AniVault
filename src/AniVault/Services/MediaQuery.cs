using System.Collections.Generic;
using AniVault.Models;

namespace AniVault.Services;

/// <summary>
/// A combinable set of library filters. Every property is optional; a null property means
/// "don't filter on this". Built by the UI (filter panel) and handed to <see cref="IMediaQueryService"/>.
/// </summary>
public sealed record MediaFilter
{
    /// <summary>Restrict to one library. Null = search across Anime, Movies and TV.</summary>
    public MediaType? MediaType { get; init; }

    /// <summary>Free text matched against titles, alternative titles, description and tag names.</summary>
    public string? Text { get; init; }

    public WatchStatus? Status { get; init; }

    public int? Year { get; init; }

    public AnimeSeason? Season { get; init; }

    /// <summary>Broadcast / release month (1-12).</summary>
    public int? Month { get; init; }

    public bool? IsFavorite { get; init; }

    public bool? IsLiked { get; init; }

    /// <summary>Restrict to items whose rating the user flagged as out of date.</summary>
    public bool? RatingOutdated { get; init; }

    /// <summary>Restrict to items the user allows on the Home page. Used only by <c>HomeViewModel</c> —
    /// there is no filter-panel UI for this.</summary>
    public bool? ShowOnHome { get; init; }

    /// <summary>Minimum personal rating (inclusive).</summary>
    public double? MinRating { get; init; }

    /// <summary>Restrict to one rating tier (神作 / 佳作 …), judged exactly as the tier label shown on
    /// the card (see <see cref="AniVault.Utilities.RatingTiers"/>). Unrated items are never in a tier.</summary>
    public RatingTier? Tier { get; init; }

    /// <summary>Tag ids the item must carry. Combined per <see cref="MatchAllTags"/>.</summary>
    public IReadOnlyList<int> TagIds { get; init; } = [];

    /// <summary>true = item must have every listed tag; false = any one is enough.</summary>
    public bool MatchAllTags { get; init; } = true;
}

/// <summary>Fields the library can be ordered by.</summary>
public enum MediaSortField
{
    Title,
    MyRating,
    BroadcastDate,
    AddedDate,
    UpdatedDate,
    CompletedDate,
    EpisodeCount,
}

/// <summary>A sort field plus direction.</summary>
public sealed record MediaSortOption(MediaSortField Field, bool Descending)
{
    public static MediaSortOption Default { get; } = new(MediaSortField.UpdatedDate, Descending: true);
}
