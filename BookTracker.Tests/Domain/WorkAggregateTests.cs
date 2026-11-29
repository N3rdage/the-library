using BookTracker.Data;
using BookTracker.Data.Models;
using Xunit;

namespace BookTracker.Tests;

// Pure domain unit tests for the Work aggregate — no EF, no container. Covers the
// ref-count relationship (Create/AppearsIn/RemoveFrom), the field methods, and
// AssignAuthorship (the authorship-building logic that moved off AuthorResolver).
[Trait("Category", TestCategories.Unit)]
public class WorkAggregateTests
{
    // --- Lifecycle / relationship -------------------------------------------

    [Fact]
    public void Create_bornAttachedToFirstBook_withFieldsAndAuthorship()
    {
        var book = TestBooks.Book("B");
        book.Id = 1;
        var author = Author.Create("Le Guin");

        var work = Work.Create(book, "  A Wizard of Earthsea  ", "  ", new DateOnly(1968, 1, 1), DatePrecision.Year, [author]);

        Assert.Equal("A Wizard of Earthsea", work.Title);
        Assert.Null(work.Subtitle); // blank → null
        Assert.Equal(new DateOnly(1968, 1, 1), work.FirstPublishedDate);
        Assert.Equal(DatePrecision.Year, work.FirstPublishedDatePrecision);
        var link = Assert.Single(work.BookWorks);  // ref count starts at 1
        Assert.Same(book, link.Book);
        Assert.Equal(0, link.Order);               // first work in the book
        var wa = Assert.Single(work.WorkAuthors);
        Assert.Equal(AuthorRole.Author, wa.Role);
        Assert.Same(author, wa.Author);
    }

    [Fact]
    public void Create_blankTitle_throws()
    {
        var book = new Book { Id = 1 };
        Assert.Throws<DomainRuleException>(() =>
            Work.Create(book, "  ", null, null, DatePrecision.Day, [Author.Create("A")]));
    }

    [Fact]
    public void Create_noContributors_throws()
    {
        var book = new Book { Id = 1 };
        Assert.Throws<DomainRuleException>(() =>
            Work.Create(book, "T", null, null, DatePrecision.Day, []));
    }

    [Fact]
    public void AppearsIn_addsBook_andIsIdempotent()
    {
        var b1 = new Book { Id = 1 };
        var b2 = new Book { Id = 2 };
        var work = Work.Create(b1, "T", null, null, DatePrecision.Day, [Author.Create("A")]);

        Assert.True(work.AppearsIn(b2));
        Assert.Equal(2, work.BookWorks.Count);
        // Order is per-book, so the work is position 0 in each of its books.
        Assert.Contains(work.BookWorks, bw => bw.Book == b2 && bw.Order == 0);
        Assert.False(work.AppearsIn(b2)); // already there → no-op
        Assert.Equal(2, work.BookWorks.Count);
    }

    [Fact]
    public void RemoveFrom_lastBook_reportsOrphaned()
    {
        var b1 = new Book { Id = 1 };
        var work = Work.Create(b1, "T", null, null, DatePrecision.Day, [Author.Create("A")]);

        var orphaned = work.RemoveFrom(b1);

        Assert.True(orphaned);          // ref count hit 0
        Assert.Empty(work.BookWorks);
    }

    [Fact]
    public void RemoveFrom_whenOnOtherBooks_isNotOrphaned()
    {
        var b1 = new Book { Id = 1 };
        var b2 = new Book { Id = 2 };
        var work = Work.Create(b1, "T", null, null, DatePrecision.Day, [Author.Create("A")]);
        work.AppearsIn(b2);

        var orphaned = work.RemoveFrom(b1);

        Assert.False(orphaned);
        var remaining = Assert.Single(work.BookWorks);
        Assert.Same(b2, remaining.Book);        // b1's link removed, b2's stays
    }

    // --- Internal constructors (the tests' seed path) ------------------------

    [Fact]
    public void InternalConstructor_storesValuesExactlyAsGiven()
    {
        var author = Author.Create("A");
        var editor = new WorkAuthor(Author.Create("E"), 3, AuthorRole.Editor);
        var genre = GenreWithId(1, "G");

        var work = new Work("  untrimmed  ", "  ", new DateOnly(1990, 1, 1), DatePrecision.Year,
            [new WorkAuthor(author, 0, AuthorRole.Author), editor], [genre]);

        Assert.Equal("  untrimmed  ", work.Title);   // not normalised, unlike UpdateDetails
        Assert.Equal("  ", work.Subtitle);
        Assert.Equal(new DateOnly(1990, 1, 1), work.FirstPublishedDate);
        Assert.Equal(DatePrecision.Year, work.FirstPublishedDatePrecision);
        Assert.Equal(2, work.WorkAuthors.Count);
        Assert.Same(editor, work.WorkAuthors.ElementAt(1));
        Assert.Same(genre, Assert.Single(work.Genres));
        Assert.Empty(work.BookWorks);
    }

    [Fact]
    public void WorkAuthorInternalConstructor_storesAuthorOrderAndRoleAsGiven()
    {
        var author = Author.Create("A");

        var wa = new WorkAuthor(author, 5, AuthorRole.Translator);

        Assert.Same(author, wa.Author);
        Assert.Equal(5, wa.Order);
        Assert.Equal(AuthorRole.Translator, wa.Role);
    }

    // --- Field methods -------------------------------------------------------

    [Fact]
    public void FillBlanksFrom_fillsOnlyEmptyFields_andMovesDateWithPrecision()
    {
        var winner = TestWorks.Work("W", subtitle: "Kept");
        var loser = TestWorks.Work("L", subtitle: " Loser sub ",
            firstPublishedDate: new DateOnly(1965, 1, 1), firstPublishedDatePrecision: DatePrecision.Year);

        var filled = winner.FillBlanksFrom(loser);

        Assert.Equal(1, filled);
        Assert.Equal("Kept", winner.Subtitle);                       // never overwritten
        Assert.Equal(new DateOnly(1965, 1, 1), winner.FirstPublishedDate);
        Assert.Equal(DatePrecision.Year, winner.FirstPublishedDatePrecision);

        var blank = TestWorks.Work("B");
        Assert.Equal(2, blank.FillBlanksFrom(loser));
        Assert.Equal(" Loser sub ", blank.Subtitle);                  // copied as stored
    }

    [Fact]
    public void FillBlanksFrom_copiesTheSynopsisWithItsSource_onlyWhenThisWorkHasNone()
    {
        var loser = TestWorks.Work("L");
        loser.SetSynopsis("Loser's text.", SynopsisSource.OpenLibrary);

        var blank = TestWorks.Work("B");
        Assert.Equal(1, blank.FillBlanksFrom(loser));
        Assert.Equal("Loser's text.", blank.Synopsis);
        Assert.Equal(SynopsisSource.OpenLibrary, blank.SynopsisSource);

        var winner = TestWorks.Work("W");
        winner.SetSynopsis("Kept.", SynopsisSource.Manual);
        Assert.Equal(0, winner.FillBlanksFrom(loser));
        Assert.Equal("Kept.", winner.Synopsis);                     // never overwritten
        Assert.Equal(SynopsisSource.Manual, winner.SynopsisSource);
    }

    [Fact]
    public void FillBlanksFrom_loserWithoutSynopsis_leavesTheWinnersNone()
    {
        var winner = TestWorks.Work("W");

        Assert.Equal(0, winner.FillBlanksFrom(TestWorks.Work("L")));
        Assert.Null(winner.Synopsis);
        Assert.Equal(SynopsisSource.None, winner.SynopsisSource);
    }

    [Fact]
    public void UpdateDetails_blankTitle_throws()
    {
        var work = TestWorks.Work("old");
        Assert.Throws<DomainRuleException>(() => work.UpdateDetails("   ", null));
    }

    [Fact]
    public void SetGenres_replacesTheCollection()
    {
        var work = TestWorks.Work("T", genres: [GenreWithId(1, "Old")]);
        var fantasy = GenreWithId(2, "Fantasy");
        work.SetGenres([fantasy]);
        Assert.Same(fantasy, Assert.Single(work.Genres));
    }

    [Fact]
    public void AdoptGenresFrom_addsOnlyTheGenresThisWorkLacks()
    {
        var fantasy = GenreWithId(1, "Fantasy");
        var horror = GenreWithId(2, "Horror");
        var winner = TestWorks.Work("W", genres: [fantasy]);
        var loser = TestWorks.Work("L", genres: [GenreWithId(1, "Fantasy"), horror]);

        var added = winner.AdoptGenresFrom(loser);

        Assert.Equal(1, added);
        Assert.Equal([fantasy, horror], winner.Genres);
    }

    // --- AssignAuthorship (moved from AuthorResolver.AssignAuthors) ----------

    [Fact]
    public void AssignAuthorship_writesAuthorsWithOrder()
    {
        var work = TestWorks.Work("Relic");
        var preston = Author.Create("Preston");
        var child = Author.Create("Child");

        work.AssignAuthorship([preston, child]);

        var rows = work.WorkAuthors.ToList();
        Assert.Equal(2, rows.Count);
        Assert.Same(preston, rows[0].Author);
        Assert.Equal(0, rows[0].Order);
        Assert.Same(child, rows[1].Author);
        Assert.Equal(1, rows[1].Order);
    }

    [Fact]
    public void AssignAuthorship_noContributors_throwsDomainRule()
    {
        var work = TestWorks.Work("x");
        Assert.Throws<DomainRuleException>(() => work.AssignAuthorship([]));
        Assert.Throws<DomainRuleException>(() => work.AssignAuthorship([], additionalContributors: []));
    }

    [Fact]
    public void AssignAuthorship_editorOnly_isValid()
    {
        var work = TestWorks.Work("Oxford Companion to Wine");
        var robinson = Author.Create("Jancis Robinson");

        work.AssignAuthorship([], [(robinson, AuthorRole.Editor)]);

        var sole = Assert.Single(work.WorkAuthors);
        Assert.Equal(AuthorRole.Editor, sole.Role);
        Assert.Same(robinson, sole.Author);
        Assert.Equal(0, sole.Order);
    }

    [Fact]
    public void AssignAuthorship_contributorsGetPerRoleOrderFromZero()
    {
        var work = TestWorks.Work("The Hobbit");
        var tolkien = Author.Create("Tolkien");
        var sergio = Author.Create("Sergio Cariello");
        var mauss = Author.Create("Doug Mauss");

        work.AssignAuthorship([tolkien], [(sergio, AuthorRole.Illustrator), (mauss, AuthorRole.Editor)]);

        Assert.Equal(3, work.WorkAuthors.Count);
        Assert.Equal(0, work.WorkAuthors.Single(wa => wa.Role == AuthorRole.Author).Order);
        Assert.Equal(0, work.WorkAuthors.Single(wa => wa.Role == AuthorRole.Illustrator).Order);
        Assert.Equal(0, work.WorkAuthors.Single(wa => wa.Role == AuthorRole.Editor).Order);
    }

    [Fact]
    public void AssignAuthorship_allowsSamePersonInMultipleRoles()
    {
        var work = TestWorks.Work("The Hobbit");
        var tolkien = Author.Create("Tolkien");

        work.AssignAuthorship([tolkien], [(tolkien, AuthorRole.Illustrator)]);

        Assert.Equal(2, work.WorkAuthors.Count);
        Assert.Contains(work.WorkAuthors, wa => wa.Role == AuthorRole.Author && wa.Author == tolkien);
        Assert.Contains(work.WorkAuthors, wa => wa.Role == AuthorRole.Illustrator && wa.Author == tolkien);
    }

    [Fact]
    public void AssignAuthorship_dedupsContributorPairsWithinRole_andSkipsAuthorRole()
    {
        var work = TestWorks.Work("x");
        var asimov = Author.Create("Asimov");
        var pohl = Author.Create("Pohl");

        work.AssignAuthorship([asimov],
        [
            (pohl, AuthorRole.Editor),
            (pohl, AuthorRole.Editor),       // duplicate (person, role) → one row
            (pohl, AuthorRole.Translator),   // different role → kept
            (asimov, AuthorRole.Author),     // Role=Author in contributors → skipped
        ]);

        Assert.Single(work.WorkAuthors, wa => wa.Author == pohl && wa.Role == AuthorRole.Editor);
        Assert.Single(work.WorkAuthors, wa => wa.Author == pohl && wa.Role == AuthorRole.Translator);
        Assert.Single(work.WorkAuthors, wa => wa.Role == AuthorRole.Author); // just asimov, no dupe
    }

    private static Genre GenreWithId(int id, string name)
    {
        var genre = Genre.Create(name);
        genre.Id = id;
        return genre;
    }
}
