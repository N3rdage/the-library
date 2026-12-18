using BookTracker.Application.Series;
using BookTracker.Application.Works;
using BookTracker.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace BookTracker.Tests;

// Integration tests for reading the cover addresses the mirror has not taken.
[Trait("Category", TestCategories.Integration)]
public class CoverRefusalsForBooksHandlerTests
{
    private const string UrlA = "https://covers.test/a.jpg";
    private const string UrlB = "https://covers.test/b.jpg";

    private readonly TestDbContextFactory _factory = new();

    private Task<IReadOnlyList<CoverRefusal>> ReadAsync(params int[] bookIds) =>
        new CoverRefusalsForBooksHandler(_factory).HandleAsync(new CoverRefusalsForBooks(bookIds));

    // A set made like Add a set (volumes 1-3, one edition each); returns the book ids and
    // the edition id of each, in volume order.
    private async Task<List<(int BookId, int EditionId)>> AddSetAsync(string name)
    {
        var result = await new AddBookSetHandler(_factory).HandleAsync(new AddBookSet(
            null, name, SeriesType.Series, null, [new ContributorInput("Omega Author", AuthorRole.Author)],
            "Omega Press", BookFormat.Hardcover, BookCondition.Good, null, BookCategory.Fiction, "1-3"));
        await using var db = _factory.CreateDbContext();
        var editions = await db.Editions
            .Where(e => e.Book.SeriesId == result.SeriesId)
            .OrderBy(e => e.Book.SeriesOrder)
            .ToListAsync();
        return editions.Select(e => (e.BookId, e.Id)).ToList();
    }

    private async Task SetEditionCoverAsync(int editionId, string url)
    {
        await using var db = _factory.CreateDbContext();
        (await db.Editions.SingleAsync(e => e.Id == editionId)).ReplaceCoverUrl(url);
        await db.SaveChangesAsync();
    }

    private async Task SetBookCoverAsync(int bookId, string url)
    {
        await using var db = _factory.CreateDbContext();
        var book = await db.Books.SingleAsync(b => b.Id == bookId);
        book.UpdateDetails(book.Title, book.Category, url);
        await db.SaveChangesAsync();
    }

    private async Task AddStateAsync(
        CoverMirrorTarget target, int targetId, string url, CoverMirrorOutcome outcome, int attempts = 2)
    {
        await using var db = _factory.CreateDbContext();
        db.CoverMirrorStates.Add(new CoverMirrorState
        {
            Target = target,
            TargetId = targetId,
            Url = url,
            Attempts = attempts,
            LastAttemptUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            NextAttemptUtc = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
            LastOutcome = outcome,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task NoIds_givesNothing() => Assert.Empty(await ReadAsync());

    [Fact]
    public async Task PermanentRefusalOnAnEditionCover_isReported()
    {
        var set = await AddSetAsync("Omega Edition Set");
        await SetEditionCoverAsync(set[0].EditionId, UrlA);
        await AddStateAsync(CoverMirrorTarget.Edition, set[0].EditionId, UrlA, CoverMirrorOutcome.PermanentRefusal);

        var rows = await ReadAsync(set[0].BookId);

        var row = Assert.Single(rows);
        Assert.Equal(set[0].BookId, row.BookId);
        Assert.Equal(CoverMirrorTarget.Edition, row.Target);
        Assert.Equal(UrlA, row.Url);
        Assert.Equal(CoverMirrorOutcome.PermanentRefusal, row.Outcome);
        Assert.Equal(2, row.Attempts);
    }

    [Fact]
    public async Task TransientFailureOnABookCover_isReportedWithItsNextTry()
    {
        var set = await AddSetAsync("Omega Book Set");
        await SetBookCoverAsync(set[1].BookId, UrlB);
        await AddStateAsync(CoverMirrorTarget.Book, set[1].BookId, UrlB, CoverMirrorOutcome.TransientFailure, 4);

        var row = Assert.Single(await ReadAsync(set[1].BookId));

        Assert.Equal(CoverMirrorTarget.Book, row.Target);
        Assert.Equal(CoverMirrorOutcome.TransientFailure, row.Outcome);
        Assert.Equal(4, row.Attempts);
        Assert.Equal(new DateTime(2026, 1, 2), row.NextAttemptUtc.Date);
    }

    [Fact]
    public async Task StaleState_isNotReported()
    {
        var set = await AddSetAsync("Omega Stale Set");
        await SetEditionCoverAsync(set[0].EditionId, UrlB);
        await AddStateAsync(CoverMirrorTarget.Edition, set[0].EditionId, UrlA, CoverMirrorOutcome.PermanentRefusal);

        Assert.Empty(await ReadAsync(set[0].BookId));
    }

    [Fact]
    public async Task BookWithNoState_givesNothing()
    {
        var set = await AddSetAsync("Omega Clean Set");
        await SetEditionCoverAsync(set[0].EditionId, UrlA);

        Assert.Empty(await ReadAsync(set[0].BookId));
    }

    [Fact]
    public async Task BookNotInTheList_isNotReported()
    {
        var set = await AddSetAsync("Omega Other Set");
        await SetEditionCoverAsync(set[2].EditionId, UrlA);
        await AddStateAsync(CoverMirrorTarget.Edition, set[2].EditionId, UrlA, CoverMirrorOutcome.PermanentRefusal);

        Assert.Empty(await ReadAsync(set[0].BookId, set[1].BookId));
    }
}
