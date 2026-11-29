using BookTracker.Application.Wishlist;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace BookTracker.Tests;

// Integration tests for ResolveWishlistHit against the SQL container.
[Trait("Category", TestCategories.Integration)]
public class ResolveWishlistHitHandlerTests
{
    private readonly TestDbContextFactory _factory = new();

    private async Task<int> SeedAsync(string title, string? isbn)
    {
        await using var db = _factory.CreateDbContext();
        var item = TestWishlistItems.Item(title, "A", isbn: isbn, isbns: isbn is null ? null : [isbn]);
        db.WishlistItems.Add(item);
        await db.SaveChangesAsync();
        return item.Id;
    }

    [Fact]
    public async Task ResolveWishlistHit_singleMatch_removesTheItemAndItsIsbnRows()
    {
        await SeedAsync("Mort", "978-0-552-13106-3");
        await SeedAsync("Other", "9781111111111");

        var result = await new ResolveWishlistHitHandler(_factory).HandleAsync(new ResolveWishlistHit("9780552131063"));

        Assert.Equal(WishlistHitOutcome.Resolved, result.Outcome);
        Assert.Equal("Mort", result.Title);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(["Other"], await db.WishlistItems.Select(w => w.Title).ToListAsync());
        Assert.Equal(1, await db.Set<WishlistItemIsbn>().CountAsync());
    }

    [Fact]
    public async Task ResolveWishlistHit_ambiguousMatch_removesNone()
    {
        await SeedAsync("Mort", "9780552131063");
        await SeedAsync("Mort (reprint)", "9780552131063");

        var result = await new ResolveWishlistHitHandler(_factory).HandleAsync(new ResolveWishlistHit("9780552131063"));

        Assert.Equal(WishlistHitOutcome.Ambiguous, result.Outcome);
        Assert.Equal(2, result.MatchCount);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(2, await db.WishlistItems.CountAsync());
    }

    [Fact]
    public async Task ResolveWishlistHit_noMatch_removesNone()
    {
        await SeedAsync("Mort", "9780552131063");

        var result = await new ResolveWishlistHitHandler(_factory).HandleAsync(new ResolveWishlistHit("9789999999999"));

        Assert.Equal(WishlistHitOutcome.None, result.Outcome);
        await using var db = _factory.CreateDbContext();
        Assert.Equal(1, await db.WishlistItems.CountAsync());
    }
}
