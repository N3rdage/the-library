using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace BookTracker.Tests.Application.Tidy.Works;

// Integration tests for the MissingWorks applier and its candidates query
// against the real database.
[Trait("Category", TestCategories.Integration)]
public class MissingWorkApplierTests
{
    private readonly TestDbContextFactory _factory = new();
    private readonly MissingWorkApplier _applier;

    // Let the seed's UpdatedAt fall on an earlier tick than the change's.
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(20);

    public MissingWorkApplierTests() => _applier = new MissingWorkApplier(TestDispatcher.For(_factory));

    private sealed record Seeded(int BookId, int GenreId, DateTime UpdatedAt);

    // One book of one work, "The Mist" by Stephen King, in a genre.
    private async Task<Seeded> SeedAsync()
    {
        await using var db = _factory.CreateDbContext();
        var genre = new Genre { Name = "Horror" };
        var king = Author.Create("Stephen King");
        var book = TestBooks.Book("Skeleton Crew", works: [TestWorks.Work("The Mist", king, genres: [genre])]);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return new Seeded(book.Id, genre.Id, book.UpdatedAt);
    }

    private Task ApplyAsync(int bookId, string title, string[] authors, int? year) =>
        _applier.ApplyAsync(
            new TidyProposalToApply(1, TidyProposalKind.MissingWorks, MissingWorksSubject.Key(bookId, title),
                MissingWorkPayload.Serialize(new MissingWorkPayload(title, authors, year))),
            CancellationToken.None);

    private async Task<List<Work>> WorksOnAsync(int bookId)
    {
        await using var db = _factory.CreateDbContext();
        return await db.Works.AsNoTracking()
            .Include(w => w.Genres).Include(w => w.WorkAuthors).ThenInclude(wa => wa.Author)
            .Where(w => w.Books.Any(b => b.Id == bookId))
            .OrderBy(w => w.Id)
            .ToListAsync();
    }

    [Fact]
    public void Kind_isMissingWorks() => Assert.Equal(TidyProposalKind.MissingWorks, _applier.Kind);

    [Fact]
    public async Task Apply_addsANewWork_withAuthorsYearAndTheFirstWorksGenres()
    {
        var s = await SeedAsync();

        await ApplyAsync(s.BookId, "Gramma", ["Stephen King"], 1984);

        var added = (await WorksOnAsync(s.BookId)).Single(w => w.Title == "Gramma");
        Assert.Equal(["Stephen King"], added.WorkAuthors.Select(wa => wa.Author.Name));
        Assert.Equal(new DateOnly(1984, 1, 1), added.FirstPublishedDate);
        Assert.Equal(DatePrecision.Year, added.FirstPublishedDatePrecision);
        Assert.Equal([s.GenreId], added.Genres.Select(g => g.Id));
    }

    [Fact]
    public async Task Apply_noAuthorInThePayload_usesTheBooksFirstWorksAuthor()
    {
        var s = await SeedAsync();

        await ApplyAsync(s.BookId, "Gramma", [], null);

        var added = (await WorksOnAsync(s.BookId)).Single(w => w.Title == "Gramma");
        Assert.Equal(["Stephen King"], added.WorkAuthors.Select(wa => wa.Author.Name));
        Assert.Null(added.FirstPublishedDate);
    }

    [Fact]
    public async Task Apply_bumpsTheBooksUpdatedAt()
    {
        var s = await SeedAsync();
        await Task.Delay(Tick);

        await ApplyAsync(s.BookId, "Gramma", ["Stephen King"], null);

        await using var db = _factory.CreateDbContext();
        Assert.True((await db.Books.AsNoTracking().SingleAsync(b => b.Id == s.BookId)).UpdatedAt > s.UpdatedAt);
    }

    [Fact]
    public async Task Apply_workAlreadyOnTheBook_isNotDuplicated_andTwiceAddsOnce()
    {
        var s = await SeedAsync();

        await ApplyAsync(s.BookId, "the mist", ["Stephen King"], 1980);
        await ApplyAsync(s.BookId, "Gramma", ["Stephen King"], null);
        await ApplyAsync(s.BookId, "Gramma", ["Stephen King"], null);

        Assert.Equal(["The Mist", "Gramma"], (await WorksOnAsync(s.BookId)).Select(w => w.Title));
    }

    [Fact]
    public async Task Apply_workOwnedElsewhere_isAttachedNotCreated()
    {
        var s = await SeedAsync();
        int elsewhere;
        await using (var db = _factory.CreateDbContext())
        {
            var other = TestBooks.Book("Night Shift", works: [TestWorks.Work("Gramma", Author.Create("Steven King"))]);
            db.Books.Add(other);
            await db.SaveChangesAsync();
            elsewhere = other.Works.Single().Id;
        }

        await ApplyAsync(s.BookId, "Gramma", ["Steven King"], 1984);

        var works = await WorksOnAsync(s.BookId);
        Assert.Contains(works, w => w.Id == elsewhere);
        await using var check = _factory.CreateDbContext();
        Assert.Equal(1, await check.Works.CountAsync(w => w.Title == "Gramma"));
    }

    // A different author from the seed's, so each order is its own Author row.
    [Theory]
    [InlineData("Le Guin, Ursula K.", "Ursula K. Le Guin")]
    [InlineData("Ursula K. Le Guin", "Le Guin, Ursula K.")]
    public async Task Apply_workOwnedElsewhereUnderTheOtherNameOrder_isAttachedNotCreated(string owned, string payloadAuthor)
    {
        var s = await SeedAsync();
        int elsewhere;
        await using (var db = _factory.CreateDbContext())
        {
            var other = TestBooks.Book("Night Shift", works: [TestWorks.Work("Gramma", Author.Create(owned))]);
            db.Books.Add(other);
            await db.SaveChangesAsync();
            elsewhere = other.Works.Single().Id;
        }

        await ApplyAsync(s.BookId, "Gramma", [payloadAuthor], 1984);

        Assert.Contains(await WorksOnAsync(s.BookId), w => w.Id == elsewhere);
        await using var check = _factory.CreateDbContext();
        Assert.Equal(1, await check.Works.CountAsync(w => w.Title == "Gramma"));
    }

    // The applier's not-found, end to end through the accept: the proposal stays
    // waiting. A book gone between the read and the write is covered in
    // MissingWorkApplierWriteTests.
    [Fact]
    public async Task Accept_bookDeletedBeforeTheRead_leavesTheProposalWaitingWithANotFoundMessage()
    {
        int bookId;
        int proposalId;
        await using (var db = _factory.CreateDbContext())
        {
            var book = TestBooks.Book("Gone", works: [TestWorks.Work("The Mist", Author.Create("Stephen King"))],
                deletedAt: DateTime.UtcNow);
            var run = new TidyRun(TidyProposalKind.MissingWorks, DateTime.UtcNow, dollarLimit: 2.00m, bookLimit: 50);
            db.Books.Add(book);
            db.TidyRuns.Add(run);
            await db.SaveChangesAsync();
            bookId = book.Id;
            var proposal = TidyProposal.Create(
                run.Id, TidyProposalKind.MissingWorks, MissingWorksSubject.Key(bookId, "Gramma"), "Gone", "", "Gramma",
                MissingWorkPayload.Serialize(new MissingWorkPayload("Gramma", ["Stephen King"], null)),
                "A reason.", 70, DateTime.UtcNow);
            db.TidyProposals.Add(proposal);
            await db.SaveChangesAsync();
            proposalId = proposal.Id;
        }

        var result = await new AcceptTidyProposalHandler(_factory, [_applier], NullLogger<AcceptTidyProposalHandler>.Instance)
            .HandleAsync(new AcceptTidyProposal(proposalId));

        Assert.False(result.Succeeded);
        Assert.Equal($"Book {bookId} not found.", result.Error);
        await using var check = _factory.CreateDbContext();
        Assert.Equal(TidyProposalState.Waiting, (await check.TidyProposals.AsNoTracking().SingleAsync(p => p.Id == proposalId)).State);
    }

    [Fact]
    public async Task Apply_noAuthorAnywhere_throwsADomainRule()
    {
        int bookId;
        await using (var db = _factory.CreateDbContext())
        {
            var book = TestBooks.Book("Empty");
            db.Books.Add(book);
            await db.SaveChangesAsync();
            bookId = book.Id;
        }

        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync(bookId, "Gramma", [], null));
    }

    [Fact]
    public async Task Apply_bookGone_throwsNotFound()
    {
        var s = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => ApplyAsync(s.BookId + 100, "Gramma", ["Stephen King"], null));
    }

    [Fact]
    public async Task Apply_unreadableSubjectOrPayload_throwsADomainRule()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            _applier.ApplyAsync(new TidyProposalToApply(1, TidyProposalKind.MissingWorks, "genre:4", "{}"), CancellationToken.None));
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            _applier.ApplyAsync(new TidyProposalToApply(1, TidyProposalKind.MissingWorks, "book:1:work:abc", "not json"), CancellationToken.None));
    }

    [Fact]
    public async Task Candidates_areMultiWorkAndCollectionWordBooks_byId_notPlainSingleWorkBooks()
    {
        await using var db = _factory.CreateDbContext();
        var author = Author.Create("Anne Author");
        var plain = TestBooks.Book("Dune", works: [TestWorks.Work("Dune", author)]);
        var multi = TestBooks.Book("Two In One", works: [TestWorks.Work("One", author), TestWorks.Work("Two", author)]);
        var titled = TestBooks.Book("The Collected Poems", works: [TestWorks.Work("Poems", author)]);
        var subtitled = TestBooks.Book("Night Shift", works: [TestWorks.Work("Night Shift", author, subtitle: "An ANTHOLOGY of horror")]);
        var gone = TestBooks.Book("Lost Tales", works: [TestWorks.Work("Lost", author)], deletedAt: DateTime.UtcNow);
        db.Books.AddRange(plain, multi, titled, subtitled, gone);
        await db.SaveChangesAsync();

        var ids = await TestDispatcher.For(_factory).Query(new GetMissingWorksCandidates());

        Assert.Equal(new[] { multi.Id, titled.Id, subtitled.Id }.Order(), ids);
    }
}
