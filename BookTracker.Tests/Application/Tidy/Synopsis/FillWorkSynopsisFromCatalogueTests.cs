using BookTracker.Application;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests.Application.Tidy.Synopsis;

// Integration tests for the fill command and the synopsis-lookup queries
// against the real database.
[Trait("Category", TestCategories.Integration)]
public class FillWorkSynopsisFromCatalogueTests
{
    private readonly TestDbContextFactory _factory = new();

    private async Task<(int BookId, int WorkId)> SeedAsync(
        string title, string? synopsis = null, SynopsisSource source = SynopsisSource.None, string? isbn = "9780575042926",
        DateTime? deletedAt = null, int works = 1)
    {
        await using var db = _factory.CreateDbContext();
        var author = Author.Create("Pratchett " + title);
        var list = Enumerable.Range(0, works).Select(i => TestWorks.Work($"{title} {i}", author)).ToList();
        if (synopsis is not null) list[0].SetSynopsis(synopsis, source);
        var book = TestBooks.Book(title, works: list,
            editions: isbn is null ? [] : [TestEditions.Edition(isbn: isbn)], deletedAt: deletedAt);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return (book.Id, list[0].Id);
    }

    private Task FillAsync(int workId, SynopsisSource source = SynopsisSource.OpenLibrary) =>
        new FillWorkSynopsisFromCatalogueHandler(_factory).HandleAsync(
            new FillWorkSynopsisFromCatalogue(workId, "  Death takes an apprentice. ", source));

    [Fact]
    public async Task Fill_emptyWork_setsTextAndSource()
    {
        var (_, workId) = await SeedAsync("Mort");

        await FillAsync(workId, SynopsisSource.Trove);

        await using var db = _factory.CreateDbContext();
        var work = await db.Works.AsNoTracking().FirstAsync(w => w.Id == workId);
        Assert.Equal("Death takes an apprentice.", work.Synopsis);
        Assert.Equal(SynopsisSource.Trove, work.SynopsisSource);
    }

    [Theory]
    [InlineData(SynopsisSource.Manual)]
    [InlineData(SynopsisSource.Ai)]
    [InlineData(SynopsisSource.GoogleBooks)]
    public async Task Fill_workWithASynopsis_isRefusedAndUnchanged(SynopsisSource existing)
    {
        var (_, workId) = await SeedAsync("Mort", "Mine.", existing);

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => FillAsync(workId));

        Assert.Equal("This work already has a synopsis.", ex.Message);
        await using var db = _factory.CreateDbContext();
        var work = await db.Works.AsNoTracking().FirstAsync(w => w.Id == workId);
        Assert.Equal(("Mine.", existing), (work.Synopsis, work.SynopsisSource));
    }

    [Theory]
    [InlineData(SynopsisSource.None)]
    [InlineData(SynopsisSource.Manual)]
    [InlineData(SynopsisSource.Ai)]
    public async Task Fill_nonCatalogueSource_isRefused(SynopsisSource source)
    {
        var (_, workId) = await SeedAsync("Mort");

        await Assert.ThrowsAsync<DomainRuleException>(() => FillAsync(workId, source));
    }

    [Fact]
    public async Task Fill_goneWork_isNotFound() =>
        await Assert.ThrowsAsync<NotFoundException>(() => FillAsync(9999));

    [Fact]
    public async Task Candidates_areLiveSingleWorkBooksWithoutASynopsis_withAnIsbn_byId()
    {
        var a = await SeedAsync("A");
        await SeedAsync("HasSynopsis", "Text.", SynopsisSource.Manual, isbn: "9780575042957");
        await SeedAsync("NoIsbn", isbn: null);
        await SeedAsync("Gone", isbn: "9780575042964", deletedAt: DateTime.UtcNow);
        await SeedAsync("Collection", isbn: "9780575042933", works: 2);
        var b = await SeedAsync("B", isbn: "9780575042940");

        var ids = await new GetSynopsisLookupCandidatesHandler(_factory).HandleAsync(new GetSynopsisLookupCandidates());

        Assert.Equal([a.BookId, b.BookId], ids);
    }

    [Fact]
    public async Task BookSynopsisLookup_readsTitleWorksAndIsbns_orNullWhenGone()
    {
        var (bookId, workId) = await SeedAsync("Mort");
        var handler = new GetBookSynopsisLookupHandler(_factory);

        var book = await handler.HandleAsync(new GetBookSynopsisLookup(bookId));

        Assert.NotNull(book);
        Assert.Equal("Mort", book.Title);
        Assert.Equal(new BookSynopsisLookupWork(workId, "Mort 0", false), Assert.Single(book.Works));
        Assert.Equal(["9780575042926"], book.Isbns);
        Assert.Null(await handler.HandleAsync(new GetBookSynopsisLookup(bookId + 1000)));
    }
}
