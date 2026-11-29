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

    [Theory]
    [InlineData(SynopsisSource.OpenLibrary)]
    [InlineData(SynopsisSource.GoogleBooks)]
    [InlineData(SynopsisSource.Trove)]
    public void TidySynopsis_catalogueText_becomesAi(SynopsisSource existing)
    {
        var work = NewWork();
        work.SetSynopsis("\"A triumph!\" Death takes an apprentice.", existing);

        work.TidySynopsis(" Death takes an apprentice.\r\n ");

        Assert.Equal("Death takes an apprentice.", work.Synopsis);
        Assert.Equal(SynopsisSource.Ai, work.SynopsisSource);
    }

    [Theory]
    [InlineData(SynopsisSource.Manual)]
    [InlineData(SynopsisSource.Ai)]
    public void TidySynopsis_handTypedOrAiText_isRefused(SynopsisSource existing)
    {
        var work = NewWork();
        work.SetSynopsis("Mine.", existing);

        var ex = Assert.Throws<DomainRuleException>(() => work.TidySynopsis("Tidied."));

        Assert.Equal("Only a synopsis from Open Library, Google Books or Trove can be tidied.", ex.Message);
        Assert.Equal("Mine.", work.Synopsis);
        Assert.Equal(existing, work.SynopsisSource);
    }

    [Fact]
    public void TidySynopsis_noSynopsis_isRefused()
    {
        var work = NewWork();

        Assert.Throws<DomainRuleException>(() => work.TidySynopsis("Tidied."));
        Assert.Null(work.Synopsis);
        Assert.Equal(SynopsisSource.None, work.SynopsisSource);
    }

    [Fact]
    public void TidySynopsis_blankText_isRefusedAndUnchanged()
    {
        var work = NewWork();
        work.SetSynopsis("Catalogue.", SynopsisSource.Trove);

        Assert.Throws<DomainRuleException>(() => work.TidySynopsis("  "));
        Assert.Equal("Catalogue.", work.Synopsis);
        Assert.Equal(SynopsisSource.Trove, work.SynopsisSource);
    }

    [Fact]
    public void SuggestSynopsis_noSynopsis_isRecordedAsAi()
    {
        var work = NewWork();

        work.SuggestSynopsis(" Death takes an apprentice.\r\n ");

        Assert.Equal("Death takes an apprentice.", work.Synopsis);
        Assert.Equal(SynopsisSource.Ai, work.SynopsisSource);
    }

    [Theory]
    [InlineData(SynopsisSource.OpenLibrary)]
    [InlineData(SynopsisSource.GoogleBooks)]
    [InlineData(SynopsisSource.Trove)]
    [InlineData(SynopsisSource.Ai)]
    [InlineData(SynopsisSource.Manual)]
    public void SuggestSynopsis_existingSynopsis_isRefusedAndUnchanged(SynopsisSource existing)
    {
        var work = NewWork();
        work.SetSynopsis("Already here.", existing);

        var ex = Assert.Throws<DomainRuleException>(() => work.SuggestSynopsis("Suggested."));

        Assert.Equal("This work already has a synopsis.", ex.Message);
        Assert.Equal("Already here.", work.Synopsis);
        Assert.Equal(existing, work.SynopsisSource);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void SuggestSynopsis_blankText_isRefused(string text)
    {
        var work = NewWork();

        Assert.Throws<DomainRuleException>(() => work.SuggestSynopsis(text));
        Assert.Null(work.Synopsis);
        Assert.Equal(SynopsisSource.None, work.SynopsisSource);
    }

    [Fact]
    public void SuggestSynopsis_overTheLimit_isRefused()
    {
        var work = NewWork();

        Assert.Throws<DomainRuleException>(() => work.SuggestSynopsis(new string('x', SynopsisRules.MaxLength + 1)));
        Assert.Null(work.Synopsis);
    }

    [Fact]
    public void BookSuggestSynopsis_noSynopsis_isRecordedAsAi()
    {
        var book = new Book();

        book.SuggestSynopsis(" The first three Discworld novels in one volume.\r\n ");

        Assert.Equal("The first three Discworld novels in one volume.", book.Synopsis);
        Assert.Equal(SynopsisSource.Ai, book.SynopsisSource);
    }

    [Theory]
    [InlineData(SynopsisSource.OpenLibrary)]
    [InlineData(SynopsisSource.GoogleBooks)]
    [InlineData(SynopsisSource.Trove)]
    [InlineData(SynopsisSource.Ai)]
    [InlineData(SynopsisSource.Manual)]
    public void BookSuggestSynopsis_existingSynopsis_isRefusedAndUnchanged(SynopsisSource existing)
    {
        var book = new Book();
        book.SetSynopsis("Already here.", existing);

        var ex = Assert.Throws<DomainRuleException>(() => book.SuggestSynopsis("Suggested."));

        Assert.Equal("This book already has a synopsis.", ex.Message);
        Assert.Equal("Already here.", book.Synopsis);
        Assert.Equal(existing, book.SynopsisSource);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BookSuggestSynopsis_blankText_isRefused(string text)
    {
        var book = new Book();

        Assert.Throws<DomainRuleException>(() => book.SuggestSynopsis(text));
        Assert.Null(book.Synopsis);
        Assert.Equal(SynopsisSource.None, book.SynopsisSource);
    }

    [Fact]
    public void BookSuggestSynopsis_overTheLimit_isRefused()
    {
        var book = new Book();

        Assert.Throws<DomainRuleException>(() => book.SuggestSynopsis(new string('x', SynopsisRules.MaxLength + 1)));
        Assert.Null(book.Synopsis);
    }
}
