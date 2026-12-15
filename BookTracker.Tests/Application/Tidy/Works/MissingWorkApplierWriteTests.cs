using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Works;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using NSubstitute;

namespace BookTracker.Tests.Application.Tidy.Works;

// The MissingWorks applier when the book or the matched work goes between its
// read and its write: the dispatcher reports the book as read, then the write
// finds nothing, which must leave the proposal waiting rather than accepted.
[Trait("Category", TestCategories.Unit)]
public class MissingWorkApplierWriteTests
{
    private const int BookId = 7;
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly MissingWorkApplier _applier;

    public MissingWorkApplierWriteTests()
    {
        _applier = new MissingWorkApplier(_dispatcher);
        _dispatcher.Query(Arg.Any<GetBookContents>(), Arg.Any<CancellationToken>())
            .Returns(new BookContents(BookId, "Skeleton Crew", null, "Stephen King",
                [new BookContentsWork(1, "The Mist", ["Stephen King"])], []));
    }

    private Task ApplyAsync() =>
        _applier.ApplyAsync(
            new TidyProposalToApply(1, TidyProposalKind.MissingWorks, MissingWorksSubject.Key(BookId, "Gramma"),
                MissingWorkPayload.Serialize(new MissingWorkPayload("Gramma", ["Stephen King"], 1984))),
            CancellationToken.None);

    [Fact]
    public async Task Create_findsTheBookGone_throwsNotFound()
    {
        _dispatcher.Query(Arg.Any<FindLibraryWork>(), Arg.Any<CancellationToken>()).Returns((int?)null);
        _dispatcher.Send(Arg.Any<CreateWorkOnBook>(), Arg.Any<CancellationToken>()).Returns((int?)null);

        var ex = await Assert.ThrowsAsync<NotFoundException>(ApplyAsync);
        Assert.Equal($"Book {BookId} not found.", ex.Message);
    }

    [Fact]
    public async Task Attach_findsTheBookOrWorkGone_throwsNotFound()
    {
        _dispatcher.Query(Arg.Any<FindLibraryWork>(), Arg.Any<CancellationToken>()).Returns((int?)42);
        _dispatcher.Send(Arg.Any<AttachWorkToBook>(), Arg.Any<CancellationToken>()).Returns((string?)null);

        var ex = await Assert.ThrowsAsync<NotFoundException>(ApplyAsync);
        Assert.Equal($"Book {BookId} or work 42 not found.", ex.Message);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateWorkOnBook>(), Arg.Any<CancellationToken>());
    }

    private Task ApplyPayloadAsync(MissingWorkPayload payload) =>
        _applier.ApplyAsync(
            new TidyProposalToApply(1, TidyProposalKind.MissingWorks, MissingWorksSubject.Key(BookId, payload.Title),
                MissingWorkPayload.Serialize(payload)),
            CancellationToken.None);

    private void StubBookWith(params BookContentsWork[] works) =>
        _dispatcher.Query(Arg.Any<GetBookContents>(), Arg.Any<CancellationToken>())
            .Returns(new BookContents(BookId, "Doctor Death", null, "Gene Wolfe", works, []));

    [Fact]
    public async Task Add_nextToANearTitleOnTheBook_isRefused()
    {
        StubBookWith(new BookContentsWork(1, "Teh Island of Doctor Death and Other Stories", ["Gene Wolfe"]));

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            ApplyPayloadAsync(new MissingWorkPayload("The Island of Doctor Death and Other Stories", ["Gene Wolfe"], null)));

        Assert.Contains("looks like the same work misspelt", ex.Message);
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateWorkOnBook>(), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<AttachWorkToBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Correction_renamesTheWork()
    {
        StubBookWith(new BookContentsWork(1, "Teh Island of Doctor Death and Other Stories", ["Gene Wolfe"]));
        _dispatcher.Query(Arg.Any<FindLibraryWork>(), Arg.Any<CancellationToken>()).Returns((int?)null);

        await ApplyPayloadAsync(new MissingWorkPayload(
            "The Island of Doctor Death and Other Stories", ["Gene Wolfe"], null, 1, "Teh Island of Doctor Death and Other Stories"));

        await _dispatcher.Received(1).Send(
            new RenameWork(1, "Teh Island of Doctor Death and Other Stories", "The Island of Doctor Death and Other Stories"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Correction_whenTheWorkIsNoLongerOnTheBook_isRefused()
    {
        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            ApplyPayloadAsync(new MissingWorkPayload("The Fog", ["Stephen King"], null, 99, "Teh Fog")));

        Assert.Contains("no longer on this book", ex.Message);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RenameWork>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Correction_whenTheBookAlreadyHasTheTitle_isANoOp()
    {
        StubBookWith(new BookContentsWork(1, "Teh Mist", ["Stephen King"]), new BookContentsWork(2, "The Mist", ["Stephen King"]));

        await ApplyPayloadAsync(new MissingWorkPayload("The Mist", ["Stephen King"], null, 1, "Teh Mist"));

        await _dispatcher.DidNotReceive().Send(Arg.Any<RenameWork>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Correction_whenAnotherLibraryWorkHasTheTitle_isRefused()
    {
        StubBookWith(new BookContentsWork(1, "The Mist", ["Stephen King"]));
        _dispatcher.Query(Arg.Any<FindLibraryWork>(), Arg.Any<CancellationToken>()).Returns((int?)42);

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() =>
            ApplyPayloadAsync(new MissingWorkPayload("The Mist Again", ["Stephen King"], null, 1, "The Mist")));

        Assert.Contains("Duplicates", ex.Message);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RenameWork>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Attach_succeeds_doesNotCreate()
    {
        _dispatcher.Query(Arg.Any<FindLibraryWork>(), Arg.Any<CancellationToken>()).Returns((int?)42);
        _dispatcher.Send(Arg.Any<AttachWorkToBook>(), Arg.Any<CancellationToken>()).Returns("Gramma");

        await ApplyAsync();

        await _dispatcher.Received(1).Send(new AttachWorkToBook(BookId, 42), Arg.Any<CancellationToken>());
        await _dispatcher.DidNotReceive().Send(Arg.Any<CreateWorkOnBook>(), Arg.Any<CancellationToken>());
    }
}
