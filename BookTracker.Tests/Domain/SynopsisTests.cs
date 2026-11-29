using BookTracker.Data;
using BookTracker.Data.Models;
using Xunit;

namespace BookTracker.Tests;

// The synopsis rules on Book and Work (shared through SynopsisRules): trimmed,
// blank stored as null with source None, at most 4000 characters, a source for
// any text, and an editor save that keeps the source of unchanged text.
[Trait("Category", TestCategories.Unit)]
public class SynopsisTests
{
    private static Work NewWork() => TestWorks.Work("Mort", Author.Create("Pratchett"));

    [Fact]
    public void SetSynopsis_trimsAndKeepsParagraphBreaks()
    {
        var book = new Book();

        book.SetSynopsis("  First.\n\nSecond.  ", SynopsisSource.GoogleBooks);

        Assert.Equal("First.\n\nSecond.", book.Synopsis);
        Assert.Equal(SynopsisSource.GoogleBooks, book.SynopsisSource);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n ")]
    public void SetSynopsis_blank_clearsTextAndSource(string? blank)
    {
        var work = NewWork();
        work.SetSynopsis("Text", SynopsisSource.Trove);

        work.SetSynopsis(blank, SynopsisSource.Manual);

        Assert.Null(work.Synopsis);
        Assert.Equal(SynopsisSource.None, work.SynopsisSource);
    }

    [Fact]
    public void SetSynopsis_atTheLimit_isAccepted_andOverIt_throwsLeavingTheOldText()
    {
        var book = new Book();
        book.SetSynopsis(new string('x', SynopsisRules.MaxLength), SynopsisSource.Ai);
        Assert.Equal(SynopsisRules.MaxLength, book.Synopsis!.Length);

        Assert.Throws<DomainRuleException>(() =>
            book.SetSynopsis(new string('y', SynopsisRules.MaxLength + 1), SynopsisSource.Manual));
        Assert.Equal(SynopsisSource.Ai, book.SynopsisSource);
        Assert.StartsWith("x", book.Synopsis);
    }

    [Fact]
    public void SetSynopsis_textWithSourceNone_throws()
    {
        Assert.Throws<DomainRuleException>(() => NewWork().SetSynopsis("Text", SynopsisSource.None));
    }

    [Fact]
    public void ReviseSynopsis_newText_recordsManual()
    {
        var work = NewWork();
        work.SetSynopsis("From the catalogue.", SynopsisSource.OpenLibrary);

        work.ReviseSynopsis("My own words.");

        Assert.Equal("My own words.", work.Synopsis);
        Assert.Equal(SynopsisSource.Manual, work.SynopsisSource);
    }

    [Fact]
    public void ReviseSynopsis_unchangedText_keepsSource_evenWithSurroundingWhitespace()
    {
        var book = new Book();
        book.SetSynopsis("From the catalogue.", SynopsisSource.OpenLibrary);

        book.ReviseSynopsis("  From the catalogue.\n");

        Assert.Equal(SynopsisSource.OpenLibrary, book.SynopsisSource);
    }

    [Fact]
    public void SetSynopsis_normalisesLineEndingsToLf()
    {
        var book = new Book();

        book.SetSynopsis("  First.\r\n\r\nSecond.\rThird.  ", SynopsisSource.GoogleBooks);

        Assert.Equal("First.\n\nSecond.\nThird.", book.Synopsis);
    }

    [Theory]
    [InlineData("One.\r\nTwo.", "One.\nTwo.")]
    [InlineData("One.\rTwo.", "One.\nTwo.")]
    [InlineData("One.\nTwo.", "One.\r\nTwo.")]
    public void ReviseSynopsis_sameTextWithOtherLineEndings_keepsSource(string stored, string sent)
    {
        var book = new Book();
        book.SetSynopsis(stored, SynopsisSource.OpenLibrary);

        book.ReviseSynopsis(sent);

        Assert.Equal(SynopsisSource.OpenLibrary, book.SynopsisSource);
    }

    [Fact]
    public void ReviseSynopsis_caseChange_isAnEdit()
    {
        var book = new Book();
        book.SetSynopsis("from the catalogue.", SynopsisSource.Trove);

        book.ReviseSynopsis("From the catalogue.");

        Assert.Equal("From the catalogue.", book.Synopsis);
        Assert.Equal(SynopsisSource.Manual, book.SynopsisSource);
    }

    [Fact]
    public void ReviseSynopsis_blankWhenNone_staysNone_andBlankOverText_clears()
    {
        var book = new Book();
        book.ReviseSynopsis("  ");
        Assert.Equal(SynopsisSource.None, book.SynopsisSource);

        book.SetSynopsis("Text", SynopsisSource.Ai);
        book.ReviseSynopsis(null);
        Assert.Null(book.Synopsis);
        Assert.Equal(SynopsisSource.None, book.SynopsisSource);
    }

    [Fact]
    public void FillSynopsisFromCatalogue_emptyWork_fills()
    {
        var work = NewWork();

        work.FillSynopsisFromCatalogue(" Text. ", SynopsisSource.OpenLibrary);

        Assert.Equal("Text.", work.Synopsis);
        Assert.Equal(SynopsisSource.OpenLibrary, work.SynopsisSource);
    }

    [Theory]
    [InlineData(SynopsisSource.Manual)]
    [InlineData(SynopsisSource.Ai)]
    [InlineData(SynopsisSource.Trove)]
    public void FillSynopsisFromCatalogue_existingSynopsis_isRefused(SynopsisSource existing)
    {
        var work = NewWork();
        work.SetSynopsis("Mine.", existing);

        var ex = Assert.Throws<DomainRuleException>(() => work.FillSynopsisFromCatalogue("Text.", SynopsisSource.OpenLibrary));

        Assert.Equal("This work already has a synopsis.", ex.Message);
        Assert.Equal("Mine.", work.Synopsis);
    }

    [Theory]
    [InlineData(SynopsisSource.None)]
    [InlineData(SynopsisSource.Ai)]
    [InlineData(SynopsisSource.Manual)]
    public void FillSynopsisFromCatalogue_nonCatalogueSource_isRefused(SynopsisSource source)
    {
        var work = NewWork();

        Assert.Throws<DomainRuleException>(() => work.FillSynopsisFromCatalogue("Text.", source));
        Assert.Null(work.Synopsis);
    }
}
