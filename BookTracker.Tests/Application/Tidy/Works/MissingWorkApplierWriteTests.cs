using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Works;
using BookTracker.Application.Works;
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
