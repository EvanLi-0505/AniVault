using AniVault.Models;
using AniVault.Utilities;

namespace AniVault.Tests;

public class RatingTiersTests
{
    [Theory]
    [InlineData(10.0, RatingTier.Masterpiece)]
    [InlineData(9.96, RatingTier.Masterpiece)] // shown as "10.0", so labelled as such
    [InlineData(9.94, RatingTier.Superb)]
    [InlineData(9.0, RatingTier.Superb)]
    [InlineData(8.96, RatingTier.Superb)]      // shown as "9.0"
    [InlineData(8.9, RatingTier.Great)]
    [InlineData(8.0, RatingTier.Great)]
    [InlineData(7.5, RatingTier.Good)]
    [InlineData(6.0, RatingTier.Decent)]
    [InlineData(5.5, RatingTier.Mediocre)]
    [InlineData(3.0, RatingTier.Poor)]
    [InlineData(2.9, RatingTier.Bad)]
    [InlineData(0.5, RatingTier.Bad)]
    public void Each_Score_Lands_In_The_Tier_Its_Displayed_Value_Belongs_To(double rating, RatingTier expected)
        => Assert.Equal(expected, RatingTiers.For(rating));

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    public void Unrated_Has_No_Tier(double? rating)
    {
        Assert.Null(RatingTiers.For(rating));
        Assert.Equal(string.Empty, RatingTiers.LabelFor(rating));
    }

    [Fact]
    public void Every_Tier_Has_A_Label()
    {
        foreach (var tier in System.Enum.GetValues<RatingTier>())
        {
            Assert.False(string.IsNullOrWhiteSpace(EnumDisplay.Label(tier)));
        }
    }

    [Fact]
    public void Bounds_Agree_With_For()
    {
        foreach (var tier in System.Enum.GetValues<RatingTier>())
        {
            var lower = RatingTiers.LowerBound(tier);
            Assert.Equal(tier, RatingTiers.For(lower == 0 ? 0.1 : lower));
            if (RatingTiers.UpperBound(tier) is { } upper)
            {
                Assert.Equal(tier, RatingTiers.For(upper - 0.1));
                Assert.NotEqual(tier, RatingTiers.For(upper));
            }
        }
    }
}
