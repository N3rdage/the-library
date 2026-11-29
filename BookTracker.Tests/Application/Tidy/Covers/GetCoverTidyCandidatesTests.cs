using BookTracker.Application.Tidy.Covers;
using BookTracker.Data.Models;

namespace BookTracker.Tests.Application.Tidy.Covers;

// Integration tests for the cover candidates and book-editions queries against
// the real database.
[Trait("Category", TestCategories.Integration)]
public class GetCoverTidyCandidatesTests
{
    private const string Placeholder = "https://p.test/placeholder.jpg";

    private readonly TestDbContextFactory _factory = new();

    private async Task<Book> SeedAsync(string title, DateTime? deletedAt = null, params Edition[] editions)
    {
        await using var db = _factory.CreateDbContext();
        var book = TestBooks.Book(title, editions: editions, deletedAt: deletedAt);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return book;
    }

    private Task<IReadOnlyList<int>> CandidatesAsync() =>
        new GetCoverTidyCandidatesHandler(_factory).HandleAsync(new GetCoverTidyCandidates());

    [Fact]
    public async Task NoCover_isFlagged()
    {
        var flagged = await SeedAsync("A", null, TestEditions.Edition(coverUrl: null));
        await SeedAsync("B", null, TestEditions.Edition(coverUrl: "https://c.test/b.jpg"));

        Assert.Equal([flagged.Id], await CandidatesAsync());
    }

    [Fact]
    public async Task BlankCover_isFlagged()
    {
        var flagged = await SeedAsync("A", null, TestEditions.Edition(coverUrl: "  "));

        Assert.Equal([flagged.Id], await CandidatesAsync());
    }

    [Fact]
    public async Task UserSupplied_isNotFlagged()
    {
        await SeedAsync("A", null, TestEditions.Edition(coverUrl: null, isUserSupplied: true));
        await SeedAsync("B", null, TestEditions.Edition(coverUrl: Placeholder, isUserSupplied: true));
        await SeedAsync("C", null, TestEditions.Edition(coverUrl: Placeholder));

        Assert.Empty(await CandidatesAsync());
    }

    [Fact]
    public async Task SharedUrlAcrossTwoBooks_flagsBoth_byIdAscending()
    {
        var first = await SeedAsync("A", null, TestEditions.Edition(coverUrl: Placeholder));
        var second = await SeedAsync("B", null, TestEditions.Edition(coverUrl: Placeholder));
        await SeedAsync("C", null, TestEditions.Edition(coverUrl: "https://c.test/c.jpg"));

        Assert.Equal([first.Id, second.Id], await CandidatesAsync());
    }

    [Fact]
    public async Task SharedUrlWithinOneBook_isNotFlagged()
    {
        await SeedAsync("A", null,
            TestEditions.Edition(isbn: "1", coverUrl: Placeholder),
            TestEditions.Edition(isbn: "2", coverUrl: Placeholder));

        Assert.Empty(await CandidatesAsync());
    }

    [Fact]
    public async Task SoftDeletedBook_isNeitherFlaggedNorCounted()
    {
        await SeedAsync("Gone", DateTime.UtcNow, TestEditions.Edition(coverUrl: null), TestEditions.Edition(isbn: "1", coverUrl: Placeholder));
        await SeedAsync("Live", null, TestEditions.Edition(coverUrl: Placeholder));

        Assert.Empty(await CandidatesAsync());
    }

    [Fact]
    public async Task BookEditions_listOnlyFlaggedOnes_withTheirFlagAndSharing()
    {
        var book = await SeedAsync("Dune", null,
            TestEditions.Edition(isbn: "1", coverUrl: null),
            TestEditions.Edition(isbn: "2", coverUrl: "https://c.test/ok.jpg"),
            TestEditions.Edition(isbn: "3", coverUrl: Placeholder),
            TestEditions.Edition(isbn: "4", coverUrl: null, isUserSupplied: true));
        await SeedAsync("Other 1", null, TestEditions.Edition(coverUrl: Placeholder));
        await SeedAsync("Other 2", null, TestEditions.Edition(coverUrl: Placeholder));
        await SeedAsync("Other 3", null, TestEditions.Edition(coverUrl: Placeholder), TestEditions.Edition(isbn: "9", coverUrl: Placeholder));

        var result = await new GetBookCoverEditionsHandler(_factory).HandleAsync(new GetBookCoverEditions(book.Id));

        Assert.NotNull(result);
        Assert.Equal("Dune", result.Title);
        Assert.Equal(["1", "3"], result.Editions.Select(e => e.Isbn));
        Assert.Equal([CoverTidyFlag.NoCover, CoverTidyFlag.SharedUrl], result.Editions.Select(e => e.Flag));
        Assert.Equal([0, 3], result.Editions.Select(e => e.OtherBooks));
    }

    [Fact]
    public async Task BookEditions_goneBook_isNull()
    {
        var gone = await SeedAsync("Gone", DateTime.UtcNow, TestEditions.Edition(coverUrl: null));

        Assert.Null(await new GetBookCoverEditionsHandler(_factory).HandleAsync(new GetBookCoverEditions(gone.Id)));
        Assert.Null(await new GetBookCoverEditionsHandler(_factory).HandleAsync(new GetBookCoverEditions(9999)));
    }
}
