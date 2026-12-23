using BookTracker.Application.Books;

namespace BookTracker.Tests.Application.Books;

[Trait("Category", TestCategories.Unit)]
public class ContentsPageComparisonTests
{
    private static readonly ComparisonWork Lanterns = new(1, "The Lantern Keepers of Marrow Bay", "Ada Fenwick");
    private static readonly ComparisonWork Orchard = new(2, "Orchard of Salt", "Ada Fenwick");

    private static ContentsEntry Line(string title, string? author = null, bool unreadable = false) =>
        new(title, author, unreadable);

    private static ContentsLineResult Single(
        ContentsEntry entry, IReadOnlyList<ComparisonWork>? book = null, IReadOnlyList<ComparisonWork>? library = null) =>
        Assert.Single(ContentsPageComparison.Compare([entry], book ?? [Lanterns, Orchard], library ?? []).Lines);

    [Fact]
    public void ExactTitle_isOnBook_withTheMatchedWork()
    {
        var result = Single(Line("Orchard of Salt"));

        Assert.Equal(ContentsLineStatus.OnBook, result.Status);
        Assert.Equal(Orchard, result.Matched);
    }

    [Fact]
    public void CaseAndSurroundingWhitespace_areIgnored()
    {
        var result = Single(Line("  ORCHARD of salt  "));

        Assert.Equal(ContentsLineStatus.OnBook, result.Status);
        Assert.Equal(2, result.Matched!.Id);
    }

    [Theory]
    [InlineData("Orchard of Salt.")]
    [InlineData("Orchard  of Salt")]
    [InlineData("Orchard-of-Salt")]
    [InlineData("The Orchard of Salt")]
    public void PunctuationSpacingAndALeadingArticle_areTheSameTitle(string printed)
    {
        var result = Single(Line(printed));

        Assert.Equal(ContentsLineStatus.OnBook, result.Status);
        Assert.Equal(Orchard, result.Matched);
    }

    [Fact]
    public void CurlyAndStraightApostrophes_areTheSameTitle()
    {
        var harrow = new ComparisonWork(3, "Harrow's Lot", "Ada Fenwick");

        var result = Single(Line("Harrow’s Lot"), book: [harrow]);

        Assert.Equal(ContentsLineStatus.OnBook, result.Status);
        Assert.Equal(harrow, result.Matched);
    }

    [Fact]
    public void ALibraryWork_differingOnlyInPunctuation_isExisting()
    {
        var other = new ComparisonWork(9, "Glass Weather", "Ines Okafor");

        var result = Single(Line("Glass Weather!", "Ines Okafor"), library: [other]);

        Assert.Equal(ContentsLineStatus.ExistingWork, result.Status);
        Assert.Equal(other, result.Matched);
    }

    [Fact]
    public void NearTitle_isOnBook()
    {
        var result = Single(Line("The Lantern Keepers of Marow Bay"));

        Assert.Equal(ContentsLineStatus.OnBook, result.Status);
        Assert.Equal(Lanterns, result.Matched);
    }

    [Fact]
    public void ALibraryWork_withTheSameTitleAndAuthor_isExisting()
    {
        var other = new ComparisonWork(9, "Glass Weather", "Ines Okafor");

        var result = Single(Line("Glass Weather", "Ines Okafor"), library: [other]);

        Assert.Equal(ContentsLineStatus.ExistingWork, result.Status);
        Assert.Equal(other, result.Matched);
    }

    [Fact]
    public void ALibraryWork_withANearTitleAndTheSameAuthor_isExisting()
    {
        var other = new ComparisonWork(9, "The Salt Cartographer", "Ines Okafor");

        var result = Single(Line("The Salt Cartographr", "Ines Okafor"), library: [other]);

        Assert.Equal(ContentsLineStatus.ExistingWork, result.Status);
        Assert.Equal(9, result.Matched!.Id);
    }

    [Fact]
    public void AuthorsAreComparedNormalised()
    {
        var other = new ComparisonWork(9, "Glass Weather", "J.R. Okafor");

        var result = Single(Line("Glass Weather", "JR Okafor"), library: [other]);

        Assert.Equal(ContentsLineStatus.ExistingWork, result.Status);
    }

    [Fact]
    public void TheSameTitle_byADifferentAuthor_staysNew()
    {
        var other = new ComparisonWork(9, "Glass Weather", "Ines Okafor");

        var result = Single(Line("Glass Weather", "Tomas Brandt"), library: [other]);

        Assert.Equal(ContentsLineStatus.New, result.Status);
        Assert.Null(result.Matched);
    }

    [Fact]
    public void WithoutAPrintedAuthor_aLibraryWorkIsNeverClaimed()
    {
        var other = new ComparisonWork(9, "Glass Weather", "Ines Okafor");

        var result = Single(Line("Glass Weather"), library: [other]);

        Assert.Equal(ContentsLineStatus.New, result.Status);
        Assert.Null(result.Matched);
    }

    [Fact]
    public void ALibraryWorkWithoutAnAuthor_isNotClaimedByAPrintedAuthor()
    {
        var other = new ComparisonWork(9, "Glass Weather", null);

        var result = Single(Line("Glass Weather", "Ines Okafor"), library: [other]);

        Assert.Equal(ContentsLineStatus.New, result.Status);
    }

    [Fact]
    public void AnUnreadableLine_isNewAndNeverMatched()
    {
        var result = Single(Line("Orchard of Salt", unreadable: true));

        Assert.Equal(ContentsLineStatus.New, result.Status);
        Assert.True(result.Entry.Unreadable);
        Assert.Null(result.Matched);
    }

    [Fact]
    public void NotOnPage_isTheBookWorksNoLineMatched()
    {
        var comparison = ContentsPageComparison.Compare(
            [Line("Orchard of Salt"), Line("Glass Weather", "Ines Okafor")], [Lanterns, Orchard], []);

        Assert.Equal([Lanterns], comparison.NotOnPage);
        Assert.Equal(
            [ContentsLineStatus.OnBook, ContentsLineStatus.New],
            comparison.Lines.Select(l => l.Status));
    }

    [Fact]
    public void AnUnreadableLine_doesNotRemoveAWorkFromNotOnPage()
    {
        var comparison = ContentsPageComparison.Compare([Line("Orchard of Salt", unreadable: true)], [Orchard], []);

        Assert.Equal([Orchard], comparison.NotOnPage);
    }
}
