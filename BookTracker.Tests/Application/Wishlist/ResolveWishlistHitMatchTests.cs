using BookTracker.Application.Wishlist;
using Xunit;

namespace BookTracker.Tests;

// The pure matching rule behind ResolveWishlistHit: no database.
[Trait("Category", TestCategories.Unit)]
public class ResolveWishlistHitMatchTests
{
    private static WishlistIsbnCandidate Cand(int id, string title, string? legacy = null, params string[] rows) =>
        new(id, title, legacy, rows);

    private static WishlistHitResult Match(string? isbn, out int id, params WishlistIsbnCandidate[] items) =>
        ResolveWishlistHitHandler.Match(isbn, items, out id);

    [Fact]
    public void HyphensAndSpaces_AreIgnored_OnBothSides()
    {
        var result = Match("978 0-345-39180-3", out var id, Cand(1, "Hobbit", "978-0345391803"));

        Assert.Equal(WishlistHitOutcome.Resolved, result.Outcome);
        Assert.Equal("Hobbit", result.Title);
        Assert.Equal(1, id);
    }

    [Fact]
    public void LowerCaseX_MatchesUpperCaseX()
    {
        var result = Match("080442957x", out var id, Cand(7, "Old", null, "080442957X"));

        Assert.Equal(WishlistHitOutcome.Resolved, result.Outcome);
        Assert.Equal(7, id);
    }

    [Fact]
    public void LegacyColumn_AndRows_BothCount()
    {
        Assert.Equal(WishlistHitOutcome.Resolved, Match("111", out _, Cand(1, "A", "111")).Outcome);
        Assert.Equal(WishlistHitOutcome.Resolved, Match("222", out _, Cand(2, "B", null, "222")).Outcome);
    }

    [Fact]
    public void SameItem_MatchingThroughLegacyAndRow_CountsOnce()
    {
        var result = Match("111", out var id, Cand(3, "A", "111", "111", "111"));

        Assert.Equal(WishlistHitOutcome.Resolved, result.Outcome);
        Assert.Equal(1, result.MatchCount);
        Assert.Equal(3, id);
    }

    [Fact]
    public void TwoDifferentItems_AreAmbiguous()
    {
        var result = Match("111", out var id, Cand(1, "A", "111"), Cand(2, "B", null, "111"));

        Assert.Equal(WishlistHitOutcome.Ambiguous, result.Outcome);
        Assert.Equal(2, result.MatchCount);
        Assert.Equal(0, id);
    }

    [Fact]
    public void NoMatch_IsNone()
    {
        var result = Match("333", out _, Cand(1, "A", "111", "222"));

        Assert.Equal(WishlistHitOutcome.None, result.Outcome);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  - ")]
    public void BlankIsbn_MatchesNothing(string? isbn)
    {
        var result = Match(isbn, out _, Cand(1, "A", ""), Cand(2, "B", null, " "));

        Assert.Equal(WishlistHitOutcome.None, result.Outcome);
    }

    [Fact]
    public void Isbn10_DoesNotMatchTheIsbn13_OfTheSameBook()
    {
        var result = Match("0345391802", out _, Cand(1, "Hobbit", "9780345391803"));

        Assert.Equal(WishlistHitOutcome.None, result.Outcome);
    }
}
