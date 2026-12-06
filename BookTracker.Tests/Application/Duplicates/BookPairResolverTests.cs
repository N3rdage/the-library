using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Duplicates;
using BookTracker.Data;
using BookTracker.Data.Models;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Application.Duplicates;

// The ordered dispatches behind each book-pair outcome, and the one-line
// descriptions, with the dispatcher stubbed.
[Trait("Category", TestCategories.Unit)]
public class BookPairResolverTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private static DuplicateBookEdition Edition(int id, int? publisherId = null, params string?[] labels) =>
        new(id, null, BookFormat.Hardcover, publisherId, null, null, DatePrecision.Day, null,
            labels.Length == 0 ? new string?[] { null } : labels);

    private static DuplicateBookView BookView(int id, params DuplicateBookEdition[] editions) =>
        new(id, $"Book {id}", "Author", editions.Length, editions.Sum(e => e.CopyLabels.Count), new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), editions);

    // Lower (id 1) has editions 10 and 11; higher (id 2) has 20 and 21. 10/20 are
    // identical and 11/21 differ by publisher, so one pair merges and, with no
    // ISBNs and equal fields, one pair is flagged.
    private static BookDuplicatePair BookPair() =>
        new(BookView(1, Edition(10, 5), Edition(11, 6)),
            BookView(2, Edition(20, 5), Edition(21, 7)),
            null, "test");

    public BookPairResolverTests()
    {
        _dispatcher.Send(Arg.Any<MergeBooks>(), Arg.Any<CancellationToken>())
            .Returns(new BookMergeResult(true, null, 2, 0, 0, 0, "Book 1", "Book 2"));
        _dispatcher.Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>())
            .Returns(new EditionMergeResult(true, null, 1, 0, "w", "l"));
    }

    private Task<BookPairResolution> ResolveAsync(BookDuplicatePair pair, BookPairOutcome outcome, int survivorId) =>
        BookPairResolver.ResolveAsync(_dispatcher, pair.Lower, pair.Higher, outcome, survivorId);

    [Fact]
    public async Task CapturedTwice_deletes_the_book_that_is_not_the_survivor()
    {
        var result = await ResolveAsync(BookPair(), BookPairOutcome.CapturedTwice, survivorId: 2);

        await _dispatcher.Received(1).Send(new DeleteBook(1), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeBooks>(), Arg.Any<CancellationToken>());
        Assert.True(result.Success);
        Assert.True(result.Changed);
        Assert.NotNull(result.Message);
    }

    [Fact]
    public async Task CapturedTwice_refusal_is_reported_and_changes_nothing()
    {
        _dispatcher.Send(Arg.Any<DeleteBook>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("A copy is lent out."));

        var result = await ResolveAsync(BookPair(), BookPairOutcome.CapturedTwice, survivorId: 1);

        Assert.False(result.Success);
        Assert.Equal("A copy is lent out.", result.ErrorMessage);
        Assert.Null(result.Message);
        Assert.False(result.Changed);
    }

    [Fact]
    public async Task SameBookTwoCopies_merges_the_books_then_each_planned_edition_pair()
    {
        var result = await ResolveAsync(BookPair(), BookPairOutcome.SameBookTwoCopies, survivorId: 1);

        Received.InOrder(() =>
        {
            _dispatcher.Send(new MergeBooks(1, 2), Arg.Any<CancellationToken>());
            _dispatcher.Send(new MergeEditions(10, 20), Arg.Any<CancellationToken>());
        });
        await _dispatcher.DidNotReceive().Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>());
        Assert.True(result.Success);
        Assert.NotNull(result.Message);
    }

    [Fact]
    public async Task SameBookTwoCopies_dismisses_lookalike_editions_it_does_not_merge()
    {
        var pair = new BookDuplicatePair(
            BookView(1, Edition(10, 5) with { EditionNumber = 1 }),
            BookView(2, Edition(20, 5) with { EditionNumber = 2 }),
            null, "test");

        var result = await ResolveAsync(pair, BookPairOutcome.SameBookTwoCopies, survivorId: 1);

        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(
            new DismissDuplicatePair(DuplicateEntityType.Edition, 10, 20, "Kept as different editions"), Arg.Any<CancellationToken>());
        Assert.True(result.Success);
    }

    [Fact]
    public async Task SameBookTwoCopies_with_the_higher_book_surviving_merges_into_it()
    {
        await ResolveAsync(BookPair(), BookPairOutcome.SameBookTwoCopies, survivorId: 2);

        await _dispatcher.Received(1).Send(new MergeBooks(2, 1), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(new MergeEditions(20, 10), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SameBookTwoCopies_edition_refusal_stops_and_reports_the_books_as_changed()
    {
        _dispatcher.Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>())
            .Returns(new EditionMergeResult(false, "Cannot merge editions.", 0, 0, null, null));

        var result = await ResolveAsync(BookPair(), BookPairOutcome.SameBookTwoCopies, survivorId: 1);

        Assert.False(result.Success);
        Assert.Equal("Cannot merge editions.", result.ErrorMessage);
        Assert.Null(result.Message);
        Assert.True(result.Changed);
        await _dispatcher.DidNotReceive().Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DifferentEditions_merges_the_books_then_dismisses_each_flagged_edition_pair()
    {
        var result = await ResolveAsync(BookPair(), BookPairOutcome.DifferentEditions, survivorId: 1);

        Received.InOrder(() =>
        {
            _dispatcher.Send(new MergeBooks(1, 2), Arg.Any<CancellationToken>());
            _dispatcher.Send(new DismissDuplicatePair(DuplicateEntityType.Edition, 10, 20, "Kept as different editions"), Arg.Any<CancellationToken>());
        });
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>());
        Assert.True(result.Success);
    }

    [Fact]
    public async Task DifferentEditions_dismissal_refusal_after_the_merge_reports_the_books_as_changed()
    {
        _dispatcher.Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("Refused."));

        var result = await ResolveAsync(BookPair(), BookPairOutcome.DifferentEditions, survivorId: 1);

        Assert.False(result.Success);
        Assert.Equal("Refused.", result.ErrorMessage);
        Assert.True(result.Changed);
    }

    [Fact]
    public async Task NotSameBook_dismisses_the_book_pair()
    {
        var result = await ResolveAsync(BookPair(), BookPairOutcome.NotSameBook, survivorId: 1);

        await _dispatcher.Received(1).Send(new DismissDuplicatePair(DuplicateEntityType.Book, 1, 2, null), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeBooks>(), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<DeleteBook>(), Arg.Any<CancellationToken>());
        Assert.True(result.Success);
    }

    [Theory]
    [InlineData(BookPairOutcome.SameBookTwoCopies)]
    [InlineData(BookPairOutcome.DifferentEditions)]
    public async Task A_failed_book_merge_stops_the_sequence(BookPairOutcome outcome)
    {
        _dispatcher.Send(Arg.Any<MergeBooks>(), Arg.Any<CancellationToken>())
            .Returns(new BookMergeResult(false, "Books could not be found.", 0, 0, 0, 0, null, null));

        var result = await ResolveAsync(BookPair(), outcome, survivorId: 1);

        Assert.False(result.Success);
        Assert.Equal("Books could not be found.", result.ErrorMessage);
        Assert.False(result.Changed);
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_survivor_outside_the_pair_is_rejected()
    {
        await Assert.ThrowsAsync<ArgumentException>(() =>
            ResolveAsync(BookPair(), BookPairOutcome.CapturedTwice, survivorId: 99));
    }

    [Fact]
    public void Same_book_description_says_how_many_editions_merge_and_how_many_stay_separate()
    {
        var pair = BookPair();

        var text = BookPairDescriptions.Describe(BookPairOutcome.SameBookTwoCopies, pair.Lower, pair.Higher);

        Assert.StartsWith(
            "Keeps “Book 1”; its 1 edition and the other's 1 edition become one edition with 2 copies. 1 edition stays separate because it is a different printing.",
            text);
        Assert.EndsWith("its notes, cover, synopsis, rating and series fill any of those the kept book has blank.", text);
    }

    [Fact]
    public void Same_book_description_says_so_when_no_edition_matches()
    {
        var survivor = BookView(1, Edition(10, 5));
        var other = BookView(2, Edition(20, 6));

        var text = BookPairDescriptions.Describe(BookPairOutcome.SameBookTwoCopies, survivor, other);

        Assert.Contains("None of the other book's 1 edition is the same printing", text);
    }
}
