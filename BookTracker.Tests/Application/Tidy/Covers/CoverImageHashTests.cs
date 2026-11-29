using BookTracker.Application.Tidy.Covers;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests.Application.Tidy.Covers;

// Integration tests for the cover tidy-up's image hashes against the real
// database: recording, the same-image count and the sweep.
[Trait("Category", TestCategories.Integration)]
public class CoverImageHashTests
{
    private const string Hash = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private const string OtherHash = "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB";

    private readonly TestDbContextFactory _factory = new();

    private async Task<Book> SeedAsync(string title, DateTime? deletedAt = null, params Edition[] editions)
    {
        await using var db = _factory.CreateDbContext();
        var book = TestBooks.Book(title, editions: editions, deletedAt: deletedAt);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return book;
    }

    private Task RecordAsync(int editionId, string url, string sha256) =>
        new RecordCoverImageHashHandler(_factory).HandleAsync(new RecordCoverImageHash(editionId, url, sha256));

    private Task<int> SameImageCountAsync(int bookId, string sha256) =>
        new GetSameCoverImageBookCountHandler(_factory).HandleAsync(new GetSameCoverImageBookCount(bookId, sha256));

    private async Task<List<CoverImageHash>> HashesAsync()
    {
        await using var db = _factory.CreateDbContext();
        return await db.CoverImageHashes.AsNoTracking().OrderBy(h => h.EditionId).ToListAsync();
    }

    // Seeds a live book with one non-user-supplied edition on url and records
    // sha256 for it; returns the book.
    private async Task<Book> SeedHashedAsync(string title, string url, string sha256, bool isUserSupplied = false, DateTime? deletedAt = null)
    {
        var book = await SeedAsync(title, deletedAt, TestEditions.Edition(coverUrl: url, isUserSupplied: isUserSupplied));
        await RecordAsync(book.Editions.Single().Id, url, sha256);
        return book;
    }

    [Fact]
    public async Task Record_addsOneRowPerEdition_andOverwritesIt()
    {
        var book = await SeedAsync("Dune", null, TestEditions.Edition(coverUrl: "https://c.test/b.jpg"));
        var editionId = book.Editions.Single().Id;

        await RecordAsync(editionId, "https://c.test/a.jpg", Hash);
        await RecordAsync(editionId, "https://c.test/b.jpg", OtherHash);

        var hash = Assert.Single(await HashesAsync());
        Assert.Equal((editionId, "https://c.test/b.jpg", OtherHash), (hash.EditionId, hash.Url, hash.Sha256));
    }

    [Fact]
    public async Task SameImage_countsOtherLiveBooksWithTheHashOnTheirCurrentUrl()
    {
        var book = await SeedHashedAsync("Dune", "https://blob.test/1.jpg", Hash);
        await SeedHashedAsync("Other 1", "https://blob.test/2.jpg", Hash);
        var twoEditions = await SeedAsync("Other 2", null,
            TestEditions.Edition(isbn: "1", coverUrl: "https://blob.test/3.jpg"),
            TestEditions.Edition(isbn: "2", coverUrl: "https://blob.test/4.jpg"));
        foreach (var edition in twoEditions.Editions) await RecordAsync(edition.Id, edition.CoverUrl!, Hash);
        await SeedHashedAsync("Different", "https://blob.test/5.jpg", OtherHash);

        Assert.Equal(2, await SameImageCountAsync(book.Id, Hash));
    }

    [Fact]
    public async Task SameImage_theBooksOwnOtherEdition_doesNotCount()
    {
        var book = await SeedAsync("Dune", null,
            TestEditions.Edition(isbn: "1", coverUrl: "https://blob.test/1.jpg"),
            TestEditions.Edition(isbn: "2", coverUrl: "https://blob.test/2.jpg"));
        foreach (var edition in book.Editions) await RecordAsync(edition.Id, edition.CoverUrl!, Hash);

        Assert.Equal(0, await SameImageCountAsync(book.Id, Hash));
    }

    [Fact]
    public async Task SameImage_hashRecordedForAUrlTheEditionNoLongerHas_neverCounts()
    {
        var book = await SeedHashedAsync("Dune", "https://blob.test/1.jpg", Hash);
        var moved = await SeedAsync("Other", null, TestEditions.Edition(coverUrl: "https://c.test/new.jpg"));
        await RecordAsync(moved.Editions.Single().Id, "https://c.test/old.jpg", Hash);

        Assert.Equal(0, await SameImageCountAsync(book.Id, Hash));
    }

    [Fact]
    public async Task SameImage_softDeletedBookAndUserSuppliedEdition_doNotCount()
    {
        var book = await SeedHashedAsync("Dune", "https://blob.test/1.jpg", Hash);
        await SeedHashedAsync("Gone", "https://blob.test/2.jpg", Hash, deletedAt: DateTime.UtcNow);
        await SeedHashedAsync("Photo", "https://blob.test/3.jpg", Hash, isUserSupplied: true);

        Assert.Equal(0, await SameImageCountAsync(book.Id, Hash));
    }

    [Fact]
    public async Task Sweep_deletesTheHashesOfGoneEditionsAndSoftDeletedBooks_only()
    {
        var live = await SeedHashedAsync("Live", "https://blob.test/1.jpg", Hash);
        await SeedHashedAsync("Gone", "https://blob.test/2.jpg", Hash, deletedAt: DateTime.UtcNow);
        await RecordAsync(999_999, "https://blob.test/3.jpg", Hash);

        await new SweepCoverImageHashesHandler(_factory).HandleAsync(new SweepCoverImageHashes());

        var hash = Assert.Single(await HashesAsync());
        Assert.Equal(live.Editions.Single().Id, hash.EditionId);
    }
}
