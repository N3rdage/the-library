using BookTracker.Data;
using BookTracker.Data.Models;
using Xunit;

namespace BookTracker.Tests;

// Pure domain unit tests — no EF, no container. Exercise the invariants that
// moved onto the Book/Edition/Copy aggregate in the back-end refactor pilot
// (docs/BACKEND-REFACTOR-DESIGN.md). Fast (<10ms each), no Docker needed.
[Trait("Category", TestCategories.Unit)]
public class BookAggregateTests
{
    [Fact]
    public void Rate_validValue_sets()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        book.Rate(4);
        Assert.Equal(4, book.Rating);
    }

    [Fact]
    public void AttachWork_appendsWithIncreasingOrder()
    {
        var book = Book.Create("Anthology", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        var first = TestWorks.Work("First");
        var second = TestWorks.Work("Second");
        var third = TestWorks.Work("Third");

        Assert.True(book.AttachWork(first));
        Assert.True(book.AttachWork(second));
        Assert.True(book.AttachWork(third));

        Assert.Equal([0, 1, 2], book.BookWorks.Select(bw => bw.Order).ToArray());
        Assert.Equal(["First", "Second", "Third"], book.BookWorks.OrderBy(bw => bw.Order).Select(bw => bw.Work.Title).ToArray());
        // Both ends of the graph are wired so the aggregate stays consistent in-memory.
        Assert.Same(book, first.BookWorks.Single().Book);
    }

    [Fact]
    public void AttachWork_alreadyAttached_isNoOp()
    {
        var book = Book.Create("Anthology", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        var work = TestWorks.Work("Only");

        Assert.True(book.AttachWork(work));
        Assert.False(book.AttachWork(work));      // second attach → no-op
        Assert.Single(book.BookWorks);
        Assert.Equal(0, book.BookWorks.Single().Order);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Rate_outOfRange_throws(int rating)
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        Assert.Throws<DomainRuleException>(() => book.Rate(rating));
    }

    [Fact]
    public void UpdateDetails_blankTitle_throws()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        Assert.Throws<DomainRuleException>(() => book.UpdateDetails("   ", BookCategory.Fiction, null));
    }

    [Fact]
    public void UpdateDetails_trimsTitleAndCover_andSetsCategory()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        book.UpdateDetails("  Dune  ", BookCategory.NonFiction, "  http://c  ");
        Assert.Equal("Dune", book.Title);
        Assert.Equal(BookCategory.NonFiction, book.Category);
        Assert.Equal("http://c", book.DefaultCoverArtUrl);
    }

    [Fact]
    public void UpdateDetails_blankCover_setsNull()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, "old");
        book.UpdateDetails("Dune", BookCategory.Fiction, "   ");
        Assert.Null(book.DefaultCoverArtUrl);
    }

    [Fact]
    public void SetCover_trimsUrl_andLeavesOtherDetailsAlone()
    {
        var book = Book.Create("Dune", BookCategory.NonFiction, BookStatus.Reading, 3, "note", "old");
        book.SetCover("  https://blob/covers/books/1.jpg  ");

        Assert.Equal("https://blob/covers/books/1.jpg", book.DefaultCoverArtUrl);
        Assert.Equal("Dune", book.Title);
        Assert.Equal(BookCategory.NonFiction, book.Category);
        Assert.Equal(BookStatus.Reading, book.Status);
        Assert.Equal(3, book.Rating);
        Assert.Equal("note", book.Notes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void SetCover_blank_setsNull(string? url)
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, "old");
        book.SetCover(url);
        Assert.Null(book.DefaultCoverArtUrl);
    }

    [Fact]
    public void UpdateNotes_trimsThenNullsBlank()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        book.UpdateNotes("  hi  ");
        Assert.Equal("hi", book.Notes);
        book.UpdateNotes("   ");
        Assert.Null(book.Notes);
    }

    [Fact]
    public void MarkRead_setsStatusRatingAndNotes_inOneGesture()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        book.MarkRead(5, "  loved it  ");

        Assert.Equal(BookStatus.Read, book.Status);
        Assert.Equal(5, book.Rating);
        Assert.Equal("loved it", book.Notes);
    }

    [Fact]
    public void MarkRead_nullNotes_leavesExistingNotesIntact()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, "keep me", null);
        book.MarkRead(4, null);

        Assert.Equal(BookStatus.Read, book.Status);
        Assert.Equal(4, book.Rating);
        Assert.Equal("keep me", book.Notes); // null notes = no change, not a wipe
    }

    [Fact]
    public void MarkRead_blankNotes_clearsExistingNotes()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, "old", null);
        book.MarkRead(3, "   ");
        Assert.Null(book.Notes);
    }

    [Fact]
    public void MarkRead_invalidRating_throws_andLeavesBookUntouched()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, null);

        Assert.Throws<DomainRuleException>(() => book.MarkRead(7, "note"));

        Assert.Equal(BookStatus.Unread, book.Status); // rating validated first → nothing applied
        Assert.Null(book.Notes);
    }

    [Fact]
    public void AddEdition_createsEditionWithSingleFirstCopy_andTrimsIsbn()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        var edition = book.AddEdition("  978-1  ", BookFormat.Hardcover, null, null, DatePrecision.Day, null, null, BookCondition.Fine);

        Assert.Same(edition, Assert.Single(book.Editions));
        Assert.Equal("978-1", edition.Isbn);
        Assert.Equal(BookCondition.Fine, Assert.Single(edition.Copies).Condition);
    }

    [Fact]
    public void AddEdition_setsEditionNumber()
    {
        var book = Book.Create("Joy of Cooking", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        var edition = book.AddEdition(null, BookFormat.Hardcover, 3, null, DatePrecision.Day, null, null, BookCondition.Good);

        Assert.Equal(3, edition.EditionNumber);
    }

    [Fact]
    public void AddEdition_nullEditionNumber_leavesItNull()
    {
        var book = Book.Create("Foundation", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        var edition = book.AddEdition(null, BookFormat.MassMarketPaperback, null, null, DatePrecision.Day, null, null, BookCondition.Good);

        Assert.Null(edition.EditionNumber);
    }

    [Fact]
    public void AddEdition_isbnIsTrimmedOnly_notNormalised()
    {
        var book = Book.Create("X", BookCategory.Fiction, BookStatus.Unread, 0, null, null);
        var edition = book.AddEdition(" 978-0-345-39180-3 ", BookFormat.Hardcover, null, null, DatePrecision.Day, null, null, BookCondition.Good);

        Assert.Equal("978-0-345-39180-3", edition.Isbn);
    }

    [Fact]
    public void Create_setsFields_trimsTitle_andNullsBlankNotesAndCover()
    {
        var book = Book.Create("  Mort  ", BookCategory.NonFiction, BookStatus.Reading, 4, "   ", "   ");

        Assert.Equal("Mort", book.Title);
        Assert.Equal(BookCategory.NonFiction, book.Category);
        Assert.Equal(BookStatus.Reading, book.Status);
        Assert.Equal(4, book.Rating);
        Assert.Null(book.Notes);
        Assert.Null(book.DefaultCoverArtUrl);
        Assert.Empty(book.Editions);
        Assert.Empty(book.BookWorks);
        Assert.Null(book.SeriesId);
    }

    [Fact]
    public void Create_trimsNotesAndCover()
    {
        var book = Book.Create("Mort", BookCategory.Fiction, BookStatus.Unread, 0, "  signed  ", "  https://c/x.jpg  ");

        Assert.Equal("signed", book.Notes);
        Assert.Equal("https://c/x.jpg", book.DefaultCoverArtUrl);
    }

    [Fact]
    public void Create_stampsDateAddedAtCreation()
    {
        var before = DateTime.UtcNow;
        var book = Book.Create("Mort", BookCategory.Fiction, BookStatus.Unread, 0, null, null);

        Assert.InRange(book.DateAdded, before, DateTime.UtcNow);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_blankTitle_throws(string title)
    {
        Assert.Throws<DomainRuleException>(() =>
            Book.Create(title, BookCategory.Fiction, BookStatus.Unread, 0, null, null));
    }

    [Fact]
    public void RemoveCopy_notLast_keepsEdition()
    {
        var edition = EditionWithCopies(1, 10, 11);
        var book = TestBooks.Book("X", editions: [edition]);

        book.RemoveCopy(10);

        Assert.Single(book.Editions);
        Assert.Equal(11, Assert.Single(edition.Copies).Id);
    }

    [Fact]
    public void RemoveCopy_last_removesEdition()
    {
        var book = TestBooks.Book("X", editions: [EditionWithCopies(1, 10)]);

        book.RemoveCopy(10);

        Assert.Empty(book.Editions);
    }

    [Fact]
    public void RemoveCopy_unknownCopy_throws()
    {
        var book = TestBooks.Book("X", editions: [EditionWithCopies(1, 10)]);

        Assert.Throws<DomainRuleException>(() => book.RemoveCopy(999));
    }

    [Fact]
    public void SoftDelete_clearsTagsAndEditionsAndStampsTombstone_butLeavesWorksToTheHandler()
    {
        var book = TestBooks.Book(
            "X",
            works: [TestWorks.Work("W")],
            tags: [new Tag { Name = "t" }],
            editions: [TestEditions.Edition(copies: [TestEditions.Copy()])]);

        book.SoftDelete();

        Assert.Empty(book.Tags);
        Assert.Empty(book.Editions);
        Assert.NotNull(book.DeletedAt);
        // Works are a shared, ref-counted aggregate — SoftDelete leaves them; the
        // DeleteBookHandler detaches and orphan-deletes them.
        Assert.Single(book.Works);
    }

    [Fact]
    public void SoftDelete_withCopyLentOut_throws_andLeavesBookUntouched()
    {
        var copy = TestEditions.Copy();
        copy.LendTo("Sam", new DateOnly(2026, 11, 1), null);
        var book = TestBooks.Book("X", editions: [TestEditions.Edition(copies: [copy])]);

        var ex = Assert.Throws<DomainRuleException>(() => book.SoftDelete());

        Assert.Contains("Return the loan first", ex.Message);
        Assert.Single(book.Editions);
        Assert.Null(book.DeletedAt);
    }

    [Fact]
    public void SoftDelete_withOnlyReturnedLoans_deletes()
    {
        var copy = TestEditions.Copy();
        var loan = copy.LendTo("Sam", new DateOnly(2026, 11, 1), null);
        copy.MarkReturned(loan.Id, new DateOnly(2026, 11, 2));
        var book = TestBooks.Book("X", editions: [TestEditions.Edition(copies: [copy])]);

        book.SoftDelete();

        Assert.NotNull(book.DeletedAt);
    }

    [Fact]
    public void Edition_AddCopy_appendsAndTrimsNotes()
    {
        var edition = TestEditions.Edition();
        var copy = edition.AddCopy(BookCondition.Good, null, "  note  ", null);

        Assert.Single(edition.Copies);
        Assert.Equal("note", copy.Notes);
    }

    [Fact]
    public void Copy_UpdateDetails_setsFields_andNullsBlankNotes()
    {
        var copy = TestEditions.Copy(condition: BookCondition.Good, notes: "old");
        copy.UpdateDetails(BookCondition.Poor, null, "  ", null);

        Assert.Equal(BookCondition.Poor, copy.Condition);
        Assert.Null(copy.Notes);
    }

    [Fact]
    public void Copy_UpdateDetails_trimsLabel()
    {
        var copy = TestEditions.Copy();
        copy.UpdateDetails(BookCondition.Good, null, null, "  reading copy  ");

        Assert.Equal("reading copy", copy.Label);
    }

    [Fact]
    public void Copy_UpdateDetails_blankLabel_storesNull()
    {
        var copy = TestEditions.Copy();
        copy.UpdateDetails(BookCondition.Good, null, null, "signed");

        copy.UpdateDetails(BookCondition.Good, null, null, "   ");

        Assert.Null(copy.Label);
    }

    [Fact]
    public void Copy_UpdateDetails_labelAtMaxLength_isKept()
    {
        var copy = TestEditions.Copy();
        var label = new string('x', Copy.LabelMaxLength);

        copy.UpdateDetails(BookCondition.Good, null, null, $" {label} ");

        Assert.Equal(label, copy.Label);
    }

    [Fact]
    public void Copy_UpdateDetails_labelTooLong_isRefused_andNothingChanges()
    {
        var copy = TestEditions.Copy(condition: BookCondition.Good, notes: "old");

        var ex = Assert.Throws<DomainRuleException>(() =>
            copy.UpdateDetails(BookCondition.Poor, null, "new", new string('x', Copy.LabelMaxLength + 1)));

        Assert.Contains($"at most {Copy.LabelMaxLength} characters", ex.Message);
        Assert.Equal(BookCondition.Good, copy.Condition);
        Assert.Equal("old", copy.Notes);
        Assert.Null(copy.Label);
    }

    [Fact]
    public void Edition_AddCopy_trimsLabel_andNullsBlank()
    {
        var edition = TestEditions.Edition();

        var labelled = edition.AddCopy(BookCondition.Good, null, null, "  Dad's  ");
        var blank = edition.AddCopy(BookCondition.Good, null, null, "  ");

        Assert.Equal("Dad's", labelled.Label);
        Assert.Null(blank.Label);
    }

    [Fact]
    public void Edition_AddCopy_labelTooLong_isRefused_andNoCopyIsAdded()
    {
        var edition = TestEditions.Edition();

        Assert.Throws<DomainRuleException>(() =>
            edition.AddCopy(BookCondition.Good, null, null, new string('x', Copy.LabelMaxLength + 1)));

        Assert.Empty(edition.Copies);
    }

    [Fact]
    public void AddTag_skipsATagAlreadyCarriedById_butAlwaysAddsANewTag()
    {
        var saved = new Tag { Id = 7, Name = "signed" };
        var book = TestBooks.Book("X", tags: [saved]);

        Assert.False(book.AddTag(new Tag { Id = 7, Name = "signed" }));
        Assert.True(book.AddTag(new Tag { Name = "new" }));
        Assert.True(book.AddTag(new Tag { Name = "new" }));

        Assert.Equal(3, book.Tags.Count);
    }

    [Fact]
    public void RemoveTag_detachesByIdAndReportsWhetherItWasThere()
    {
        var book = TestBooks.Book("X", tags: [new Tag { Id = 7, Name = "signed" }]);

        Assert.False(book.RemoveTag(8));
        Assert.True(book.RemoveTag(7));
        Assert.Empty(book.Tags);
    }

    [Fact]
    public void AdoptTagsFrom_addsTheMissingTagsAndEmptiesTheOtherBook()
    {
        var shared = new Tag { Id = 1, Name = "a" };
        var winner = TestBooks.Book("W", tags: [shared]);
        var loser = TestBooks.Book("L", tags: [shared, new Tag { Id = 2, Name = "b" }]);

        Assert.Equal(1, winner.AdoptTagsFrom(loser));

        Assert.Equal([1, 2], winner.Tags.Select(t => t.Id).Order());
        Assert.Empty(loser.Tags);
    }

    [Fact]
    public void MoveEditionsTo_repointsEachEditionAndEmptiesThisBook()
    {
        var winner = TestBooks.Book("W");
        winner.Id = 5;
        var loser = TestBooks.Book("L", editions: [EditionWithCopies(1, 10), EditionWithCopies(2, 20)]);
        var editions = loser.Editions.ToList();

        Assert.Equal(2, loser.MoveEditionsTo(winner));

        Assert.Empty(loser.Editions);
        Assert.All(editions, e => Assert.Equal(5, e.BookId));
    }

    private static Edition EditionWithCopies(int editionId, params int[] copyIds)
    {
        var copies = copyIds.Select(id =>
        {
            var copy = TestEditions.Copy();
            copy.Id = id;
            return copy;
        });
        var edition = TestEditions.Edition(copies: copies);
        edition.Id = editionId;
        return edition;
    }
}
