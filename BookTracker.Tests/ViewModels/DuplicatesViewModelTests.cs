using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Duplicates;
using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Web.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.ViewModels;

[Trait("Category", TestCategories.Unit)]
public class DuplicatesViewModelTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private DuplicatesViewModel CreateVm() => new(_dispatcher);

    private static AuthorDuplicatePair ActiveAuthorPair(int a, int b) =>
        new(new DuplicateAuthorView(a, $"Author {a}", 0, null, null),
            new DuplicateAuthorView(b, $"Author {b}", 0, null, null),
            null, "test");

    private static AuthorDuplicatePair DismissedAuthorPair(int a, int b, int ignoredId) =>
        new(new DuplicateAuthorView(a, $"Author {a}", 0, null, null),
            new DuplicateAuthorView(b, $"Author {b}", 0, null, null),
            new DismissalInfo(ignoredId, DateTime.UtcNow, null),
            "test");

    private void ReturnsReport(DuplicateReport report) =>
        _dispatcher.Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>()).Returns(report);

    [Fact]
    public async Task LoadAsync_populates_active_and_dismissed_splits_per_tab()
    {
        ReturnsReport(new DuplicateReport(
            Authors: [ActiveAuthorPair(1, 2), DismissedAuthorPair(3, 4, 99)],
            Works: [],
            Books: [],
            Editions: []));

        var vm = CreateVm();
        await vm.LoadAsync();

        Assert.False(vm.Loading);
        Assert.Single(vm.ActiveAuthorPairs);
        Assert.Single(vm.DismissedAuthorPairs);
        Assert.Equal(1, vm.ActiveCount(DuplicateEntityType.Author));
        Assert.Equal(0, vm.ActiveCount(DuplicateEntityType.Work));
    }

    [Fact]
    public async Task LoadAsync_sweeps_orphaned_dismissals_before_querying_the_report()
    {
        ReturnsReport(new DuplicateReport([], [], [], []));

        var vm = CreateVm();
        await vm.LoadAsync();

        Received.InOrder(() =>
        {
            _dispatcher.Send(Arg.Any<SweepOrphanedDismissals>(), Arg.Any<CancellationToken>());
            _dispatcher.Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task DismissAsync_sends_the_command_and_reloads()
    {
        ReturnsReport(new DuplicateReport([], [], [], []));

        var vm = CreateVm();
        await vm.LoadAsync();
        _dispatcher.ClearReceivedCalls();

        await vm.DismissAsync(DuplicateEntityType.Author, 2, 1, "note");

        // IDs should normalise (lower, higher) inside the handler; VM passes through as-is.
        await _dispatcher.Received(1).Send(new DismissDuplicatePair(DuplicateEntityType.Author, 2, 1, "note"), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
        Assert.NotNull(vm.SuccessMessage);
    }

    [Fact]
    public async Task UnignoreAsync_sends_the_restore_command_and_reloads()
    {
        ReturnsReport(new DuplicateReport([], [], [], []));

        var vm = CreateVm();
        await vm.LoadAsync();
        _dispatcher.ClearReceivedCalls();

        await vm.UnignoreAsync(42);

        await _dispatcher.Received(1).Send(new RestoreDismissedDuplicate(42), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
        Assert.NotNull(vm.SuccessMessage);
    }

    [Fact]
    public async Task DismissAsync_domain_refusal_sets_Error_and_skips_the_success_message_and_reload()
    {
        ReturnsReport(new DuplicateReport([], [], [], []));
        var vm = CreateVm();
        await vm.LoadAsync();
        _dispatcher.ClearReceivedCalls();
        _dispatcher.Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("Pair is already dismissed."));

        await vm.DismissAsync(DuplicateEntityType.Author, 1, 2);

        Assert.Equal("Pair is already dismissed.", vm.Error);
        Assert.Null(vm.SuccessMessage);
        await _dispatcher.DidNotReceive().Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DismissAsync_refusal_after_success_clears_the_earlier_success_message()
    {
        ReturnsReport(new DuplicateReport([], [], [], []));
        var vm = CreateVm();
        await vm.LoadAsync();
        await vm.UnignoreAsync(42);
        Assert.NotNull(vm.SuccessMessage);
        _dispatcher.Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("Pair is already dismissed."));

        await vm.DismissAsync(DuplicateEntityType.Author, 1, 2);

        Assert.Null(vm.SuccessMessage);
        Assert.Equal("Pair is already dismissed.", vm.Error);
    }

    [Fact]
    public async Task UnignoreAsync_refusal_after_success_clears_the_earlier_success_message()
    {
        ReturnsReport(new DuplicateReport([], [], [], []));
        var vm = CreateVm();
        await vm.LoadAsync();
        await vm.DismissAsync(DuplicateEntityType.Author, 1, 2);
        Assert.NotNull(vm.SuccessMessage);
        _dispatcher.Send(Arg.Any<RestoreDismissedDuplicate>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Dismissal 42 not found."));

        await vm.UnignoreAsync(42);

        Assert.Null(vm.SuccessMessage);
        Assert.Equal("Dismissal 42 not found.", vm.Error);
    }

    [Fact]
    public async Task UnignoreAsync_not_found_sets_Error()
    {
        ReturnsReport(new DuplicateReport([], [], [], []));
        var vm = CreateVm();
        await vm.LoadAsync();
        _dispatcher.Send(Arg.Any<RestoreDismissedDuplicate>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Dismissal 42 not found."));

        await vm.UnignoreAsync(42);

        Assert.Equal("Dismissal 42 not found.", vm.Error);
        Assert.Null(vm.SuccessMessage);
    }

    [Fact]
    public async Task DismissAsync_fault_propagates()
    {
        ReturnsReport(new DuplicateReport([], [], [], []));
        var vm = CreateVm();
        await vm.LoadAsync();
        _dispatcher.Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException("db down"));

        await Assert.ThrowsAsync<TimeoutException>(() => vm.DismissAsync(DuplicateEntityType.Author, 1, 2));

        Assert.Null(vm.Error);
    }

    // ─── book-pair outcomes ───────────────────────────────────────────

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

    private DuplicatesViewModel LoadedVm()
    {
        ReturnsReport(new DuplicateReport([], [], [], []));
        _dispatcher.Send(Arg.Any<MergeBooks>(), Arg.Any<CancellationToken>())
            .Returns(new BookMergeResult(true, null, 2, 0, 0, 0, "Book 1", "Book 2"));
        _dispatcher.Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>())
            .Returns(new EditionMergeResult(true, null, 1, 0, "w", "l"));
        return CreateVm();
    }

    [Fact]
    public async Task CapturedTwice_deletes_the_book_that_is_not_the_survivor_and_reloads()
    {
        var vm = LoadedVm();

        await vm.ResolveBookPairAsync(BookPair(), BookPairOutcome.CapturedTwice, survivorId: 2);

        await _dispatcher.Received(1).Send(new DeleteBook(1), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeBooks>(), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
        Assert.NotNull(vm.SuccessMessage);
    }

    [Fact]
    public async Task CapturedTwice_refusal_shows_the_error_and_does_not_reload()
    {
        var vm = LoadedVm();
        _dispatcher.Send(Arg.Any<DeleteBook>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("A copy is lent out."));

        await vm.ResolveBookPairAsync(BookPair(), BookPairOutcome.CapturedTwice, survivorId: 1);

        Assert.Equal("A copy is lent out.", vm.Error);
        Assert.Null(vm.SuccessMessage);
        await _dispatcher.DidNotReceive().Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SameBookTwoCopies_merges_the_books_then_each_planned_edition_pair()
    {
        var vm = LoadedVm();

        await vm.ResolveBookPairAsync(BookPair(), BookPairOutcome.SameBookTwoCopies, survivorId: 1);

        Received.InOrder(() =>
        {
            _dispatcher.Send(new MergeBooks(1, 2), Arg.Any<CancellationToken>());
            _dispatcher.Send(new MergeEditions(10, 20), Arg.Any<CancellationToken>());
            _dispatcher.Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
        });
        await _dispatcher.DidNotReceive().Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>());
        Assert.NotNull(vm.SuccessMessage);
    }

    [Fact]
    public async Task SameBookTwoCopies_dismisses_lookalike_editions_it_does_not_merge()
    {
        var vm = LoadedVm();
        var pair = new BookDuplicatePair(
            BookView(1, Edition(10, 5) with { EditionNumber = 1 }),
            BookView(2, Edition(20, 5) with { EditionNumber = 2 }),
            null, "test");

        await vm.ResolveBookPairAsync(pair, BookPairOutcome.SameBookTwoCopies, survivorId: 1);

        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(
            new DismissDuplicatePair(DuplicateEntityType.Edition, 10, 20, "Kept as different editions"), Arg.Any<CancellationToken>());
        Assert.NotNull(vm.SuccessMessage);
    }

    [Fact]
    public async Task SameBookTwoCopies_with_the_higher_book_surviving_merges_into_it()
    {
        var vm = LoadedVm();

        await vm.ResolveBookPairAsync(BookPair(), BookPairOutcome.SameBookTwoCopies, survivorId: 2);

        await _dispatcher.Received(1).Send(new MergeBooks(2, 1), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(new MergeEditions(20, 10), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SameBookTwoCopies_edition_refusal_stops_keeps_the_error_and_still_reloads()
    {
        var vm = LoadedVm();
        _dispatcher.Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>())
            .Returns(new EditionMergeResult(false, "Cannot merge editions.", 0, 0, null, null));

        await vm.ResolveBookPairAsync(BookPair(), BookPairOutcome.SameBookTwoCopies, survivorId: 1);

        Assert.Equal("Cannot merge editions.", vm.Error);
        Assert.Null(vm.SuccessMessage);
        await _dispatcher.Received(1).Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DifferentEditions_merges_the_books_then_dismisses_each_flagged_edition_pair()
    {
        var vm = LoadedVm();

        await vm.ResolveBookPairAsync(BookPair(), BookPairOutcome.DifferentEditions, survivorId: 1);

        Received.InOrder(() =>
        {
            _dispatcher.Send(new MergeBooks(1, 2), Arg.Any<CancellationToken>());
            _dispatcher.Send(new DismissDuplicatePair(DuplicateEntityType.Edition, 10, 20, "Kept as different editions"), Arg.Any<CancellationToken>());
            _dispatcher.Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
        });
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>());
        Assert.NotNull(vm.SuccessMessage);
    }

    [Fact]
    public async Task NotSameBook_dismisses_the_book_pair()
    {
        var vm = LoadedVm();

        await vm.ResolveBookPairAsync(BookPair(), BookPairOutcome.NotSameBook, survivorId: 1);

        await _dispatcher.Received(1).Send(new DismissDuplicatePair(DuplicateEntityType.Book, 1, 2, null), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeBooks>(), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<DeleteBook>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(BookPairOutcome.SameBookTwoCopies)]
    [InlineData(BookPairOutcome.DifferentEditions)]
    public async Task A_failed_book_merge_stops_the_sequence_and_shows_the_error(BookPairOutcome outcome)
    {
        var vm = LoadedVm();
        _dispatcher.Send(Arg.Any<MergeBooks>(), Arg.Any<CancellationToken>())
            .Returns(new BookMergeResult(false, "Books could not be found.", 0, 0, 0, 0, null, null));

        await vm.ResolveBookPairAsync(BookPair(), outcome, survivorId: 1);

        Assert.Equal("Books could not be found.", vm.Error);
        Assert.Null(vm.SuccessMessage);
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_survivor_outside_the_pair_is_rejected()
    {
        var vm = LoadedVm();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            vm.ResolveBookPairAsync(BookPair(), BookPairOutcome.CapturedTwice, survivorId: 99));
    }

    [Fact]
    public void Same_book_description_says_how_many_editions_merge_and_how_many_stay_separate()
    {
        var pair = BookPair();

        var text = DuplicatesViewModel.DescribeBookPairOutcome(BookPairOutcome.SameBookTwoCopies, pair.Lower, pair.Higher);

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

        var text = DuplicatesViewModel.DescribeBookPairOutcome(BookPairOutcome.SameBookTwoCopies, survivor, other);

        Assert.Contains("None of the other book's 1 edition is the same printing", text);
    }

    [Fact]
    public void ActiveCount_returns_zero_before_load()
    {
        var vm = CreateVm();
        Assert.Equal(0, vm.ActiveCount(DuplicateEntityType.Author));
        Assert.Empty(vm.ActiveAuthorPairs);
    }
}
