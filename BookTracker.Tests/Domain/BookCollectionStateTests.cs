using BookTracker.Data;
using BookTracker.Data.Models;
using Xunit;

namespace BookTracker.Tests;

// Book's collection state rules (SetCollectionState, FlagAsSuspectedCollection,
// and AttachWork's move to NotVerified), no EF.
[Trait("Category", TestCategories.Unit)]
public class BookCollectionStateTests
{
    private static Book NewBook() => Book.Create("Anthology", BookCategory.Fiction, BookStatus.Unread, 0, null, null);

    private static Book BookIn(BookCollectionState state) => TestBooks.Book("Anthology", collectionState: state);

    [Fact]
    public void NewBook_isNothingSaid()
    {
        Assert.Equal(BookCollectionState.NothingSaid, NewBook().CollectionState);
    }

    [Theory]
    [InlineData(BookCollectionState.NothingSaid, BookCollectionState.NotVerified)]
    [InlineData(BookCollectionState.Suspected, BookCollectionState.Verified)]
    [InlineData(BookCollectionState.NotVerified, BookCollectionState.NotACollection)]
    [InlineData(BookCollectionState.Verified, BookCollectionState.NotVerified)]
    [InlineData(BookCollectionState.NotACollection, BookCollectionState.Verified)]
    [InlineData(BookCollectionState.Verified, BookCollectionState.Verified)]
    public void SetCollectionState_choice_isAllowedFromAnyState(BookCollectionState from, BookCollectionState to)
    {
        var book = BookIn(from);

        book.SetCollectionState(to);

        Assert.Equal(to, book.CollectionState);
    }

    [Theory]
    [InlineData(BookCollectionState.NothingSaid)]
    [InlineData(BookCollectionState.Suspected)]
    [InlineData((BookCollectionState)99)]
    public void SetCollectionState_notAChoice_throws_andLeavesState(BookCollectionState state)
    {
        var book = BookIn(BookCollectionState.Verified);

        Assert.Throws<DomainRuleException>(() => book.SetCollectionState(state));
        Assert.Equal(BookCollectionState.Verified, book.CollectionState);
    }

    [Fact]
    public void Flag_fromNothingSaid_movesToSuspected()
    {
        var book = NewBook();

        Assert.True(book.FlagAsSuspectedCollection());
        Assert.Equal(BookCollectionState.Suspected, book.CollectionState);
    }

    [Theory]
    [InlineData(BookCollectionState.Suspected)]
    [InlineData(BookCollectionState.NotVerified)]
    [InlineData(BookCollectionState.Verified)]
    [InlineData(BookCollectionState.NotACollection)]
    public void Flag_fromAnyOtherState_isNoOp(BookCollectionState state)
    {
        var book = BookIn(state);

        Assert.False(book.FlagAsSuspectedCollection());
        Assert.Equal(state, book.CollectionState);
    }

    [Theory]
    [InlineData(BookCollectionState.NothingSaid)]
    [InlineData(BookCollectionState.Suspected)]
    public void AttachWork_secondWork_fromUnchosenState_movesToNotVerified(BookCollectionState state)
    {
        var book = BookIn(state);
        book.AttachWork(TestWorks.Work("First"));
        Assert.Equal(state, book.CollectionState);

        book.AttachWork(TestWorks.Work("Second"));

        Assert.Equal(BookCollectionState.NotVerified, book.CollectionState);
    }

    [Theory]
    [InlineData(BookCollectionState.Verified)]
    [InlineData(BookCollectionState.NotACollection)]
    [InlineData(BookCollectionState.NotVerified)]
    public void AttachWork_secondWork_leavesDrewsChoice(BookCollectionState state)
    {
        var book = BookIn(state);
        book.AttachWork(TestWorks.Work("First"));

        book.AttachWork(TestWorks.Work("Second"));

        Assert.Equal(state, book.CollectionState);
    }

    [Fact]
    public void AttachWork_sameWorkTwice_doesNotMove()
    {
        var book = NewBook();
        var work = TestWorks.Work("Only");
        book.AttachWork(work);

        book.AttachWork(work);

        Assert.Equal(BookCollectionState.NothingSaid, book.CollectionState);
    }
}
