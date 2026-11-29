using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Data;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests.Application.Tidy.Genres;

// Integration tests for the BookGenres applier against the real database:
// genres replaced per work, the book's UpdatedAt bumped, and the refusals.
[Trait("Category", TestCategories.Integration)]
public class BookGenresApplierTests
{
    private readonly TestDbContextFactory _factory = new();
    private readonly BookGenresApplier _applier;

    // Let the seed's UpdatedAt fall on an earlier tick than the change's.
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(20);

    public BookGenresApplierTests() => _applier = new BookGenresApplier(TestDispatcher.For(_factory));

    private sealed record Seeded(int BookId, int WorkA, int WorkB, int Fantasy, int HighFantasy, int History, DateTime UpdatedAt);

    // One book of two works: A carries Fantasy and High Fantasy, B carries History.
    private async Task<Seeded> SeedAsync()
    {
        await using var db = _factory.CreateDbContext();
        var fantasy = new Genre { Name = "Fantasy" };
        var highFantasy = new Genre { Name = "High (Epic) Fantasy", ParentGenre = fantasy };
        var history = new Genre { Name = "History" };
        var author = Author.Create("Anne Author");
        var workA = TestWorks.Work("Work A", author, genres: [fantasy, highFantasy]);
        var workB = TestWorks.Work("Work B", author, genres: [history]);
        var book = TestBooks.Book("Both", works: [workA, workB]);
        db.Books.Add(book);
        await db.SaveChangesAsync();
        return new Seeded(book.Id, workA.Id, workB.Id, fantasy.Id, highFantasy.Id, history.Id, book.UpdatedAt);
    }

    private Task ApplyAsync(int bookId, string payload) =>
        _applier.ApplyAsync(new TidyProposalToApply(1, TidyProposalKind.BookGenres, $"book:{bookId}", payload), CancellationToken.None);

    private static string Payload(params (int WorkId, int[] Genres)[] works) =>
        BookGenresPayload.Serialize(works.Select(w => new BookGenresWorkPayload(w.WorkId, w.Genres)));

    private async Task<Dictionary<int, int[]>> GenresByWorkAsync()
    {
        await using var db = _factory.CreateDbContext();
        var works = await db.Works.AsNoTracking().Include(w => w.Genres).ToListAsync();
        return works.ToDictionary(w => w.Id, w => w.Genres.Select(g => g.Id).Order().ToArray());
    }

    private async Task<DateTime> UpdatedAtAsync(int bookId)
    {
        await using var db = _factory.CreateDbContext();
        return (await db.Books.AsNoTracking().SingleAsync(b => b.Id == bookId)).UpdatedAt;
    }

    [Fact]
    public void Kind_isBookGenres() => Assert.Equal(TidyProposalKind.BookGenres, _applier.Kind);

    [Fact]
    public async Task Apply_replacesEachWorksGenres_andLeavesOthersAlone()
    {
        var s = await SeedAsync();

        await ApplyAsync(s.BookId, Payload((s.WorkA, [s.HighFantasy])));

        var genres = await GenresByWorkAsync();
        Assert.Equal([s.HighFantasy], genres[s.WorkA]);
        Assert.Equal([s.History], genres[s.WorkB]);
    }

    [Fact]
    public async Task Apply_severalWorks_setsEachToItsOwnSet_includingNone()
    {
        var s = await SeedAsync();

        await ApplyAsync(s.BookId, Payload((s.WorkA, []), (s.WorkB, [s.Fantasy, s.History])));

        var genres = await GenresByWorkAsync();
        Assert.Empty(genres[s.WorkA]);
        Assert.Equal(new[] { s.Fantasy, s.History }.Order(), genres[s.WorkB]);
    }

    [Fact]
    public async Task Apply_bumpsTheBooksUpdatedAt()
    {
        var s = await SeedAsync();
        await Task.Delay(Tick);

        await ApplyAsync(s.BookId, Payload((s.WorkA, [s.HighFantasy])));

        Assert.True(await UpdatedAtAsync(s.BookId) > s.UpdatedAt);
    }

    [Fact]
    public async Task Apply_twice_leavesTheSameGenres()
    {
        var s = await SeedAsync();
        var payload = Payload((s.WorkA, [s.HighFantasy]));

        await ApplyAsync(s.BookId, payload);
        await ApplyAsync(s.BookId, payload);

        Assert.Equal([s.HighFantasy], (await GenresByWorkAsync())[s.WorkA]);
    }

    [Fact]
    public async Task Apply_bookGone_throwsNotFound()
    {
        var s = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => ApplyAsync(s.BookId + 100, Payload((s.WorkA, [s.History]))));
    }

    [Fact]
    public async Task Apply_workGone_throwsNotFound_andChangesNothing()
    {
        var s = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() =>
            ApplyAsync(s.BookId, Payload((s.WorkA, [s.History]), (s.WorkB + 100, [s.History]))));

        Assert.Equal(new[] { s.Fantasy, s.HighFantasy }.Order(), (await GenresByWorkAsync())[s.WorkA]);
    }

    [Fact]
    public async Task Apply_workNoLongerInTheBook_throwsADomainRule()
    {
        var s = await SeedAsync();
        int otherWork;
        await using (var db = _factory.CreateDbContext())
        {
            var other = TestBooks.Book("Other", works: [TestWorks.Work("Elsewhere", Author.Create("Bo Other"))]);
            db.Books.Add(other);
            await db.SaveChangesAsync();
            otherWork = other.Works.Single().Id;
        }

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync(s.BookId, Payload((otherWork, [s.History]))));

        Assert.Contains("no longer in this book", ex.Message);
    }

    [Fact]
    public async Task Apply_genreGone_throwsNotFound_andChangesNothing()
    {
        var s = await SeedAsync();

        await Assert.ThrowsAsync<NotFoundException>(() => ApplyAsync(s.BookId, Payload((s.WorkA, [s.History, s.History + 1000]))));

        Assert.Equal(new[] { s.Fantasy, s.HighFantasy }.Order(), (await GenresByWorkAsync())[s.WorkA]);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    public async Task Apply_unreadablePayload_throwsADomainRule(string payload)
    {
        var s = await SeedAsync();

        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync(s.BookId, payload));
    }

    [Fact]
    public async Task Apply_subjectThatIsNotABook_throwsADomainRule()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() =>
            _applier.ApplyAsync(new TidyProposalToApply(1, TidyProposalKind.BookGenres, "genre:4", Payload()), CancellationToken.None));
    }
}
