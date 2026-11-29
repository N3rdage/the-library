using BookTracker.Application.Works;
using Xunit;

namespace BookTracker.Tests;

[Trait("Category", TestCategories.Unit)]
public class ContentsParserTests
{
    private static string[] Titles(string text) => ContentsParser.Parse(text).Select(l => l.Title).ToArray();

    [Fact]
    public void PlainLines_becomeTitlesWithNoAuthor()
    {
        var lines = ContentsParser.Parse("The Mist\nApt Pupil");

        Assert.Equal([new ContentsLine("The Mist", null), new ContentsLine("Apt Pupil", null)], lines);
    }

    [Fact]
    public void TitleSlashAuthor_splitsIntoBoth()
    {
        var line = Assert.Single(ContentsParser.Parse("The Mist / Stephen King"));

        Assert.Equal(new ContentsLine("The Mist", "Stephen King"), line);
    }

    [Fact]
    public void MoreThanOneSeparator_splitsOnTheLastOne()
    {
        var line = Assert.Single(ContentsParser.Parse("Rock / Roll / Chuck Berry"));

        Assert.Equal(new ContentsLine("Rock / Roll", "Chuck Berry"), line);
    }

    [Fact]
    public void BareSlashInTitle_staysIntact()
    {
        var line = Assert.Single(ContentsParser.Parse("AC/DC Live"));

        Assert.Equal(new ContentsLine("AC/DC Live", null), line);
    }

    [Fact]
    public void EmptyAuthorAfterSlash_becomesNull()
    {
        var line = Assert.Single(ContentsParser.Parse("The Mist / \r\n"));

        Assert.Equal(new ContentsLine("The Mist", null), line);
    }

    [Theory]
    [InlineData("1. The Mist")]
    [InlineData("12) The Mist")]
    [InlineData("- The Mist")]
    [InlineData("* The Mist")]
    [InlineData("• The Mist")]
    public void LeadingListMarkers_areStripped(string line)
    {
        Assert.Equal(["The Mist"], Titles(line));
    }

    [Theory]
    [InlineData("The Mist ........ 23")]
    [InlineData("The Mist.....23")]
    [InlineData("The Mist   23")]
    [InlineData("The Mist\t23")]
    public void TrailingPageNumbers_areStripped(string line)
    {
        Assert.Equal(["The Mist"], Titles(line));
    }

    [Fact]
    public void PageNumberAfterAuthor_isStripped()
    {
        var line = Assert.Single(ContentsParser.Parse("The Mist / Stephen King ..... 23"));

        Assert.Equal(new ContentsLine("The Mist", "Stephen King"), line);
    }

    [Theory]
    [InlineData("1984")]
    [InlineData("  1984  ")]
    [InlineData("1. 1984")]
    public void DigitsOnlyTitle_isKept(string line)
    {
        Assert.Equal(["1984"], Titles(line));
    }

    [Fact]
    public void TitleEndingInANumberWithOneSpace_isKept()
    {
        Assert.Equal(["Fahrenheit 451"], Titles("Fahrenheit 451"));
    }

    [Fact]
    public void BlankLines_areSkipped()
    {
        Assert.Equal(["A", "B"], Titles("\n  \nA\n\n\t\nB\n"));
    }

    [Fact]
    public void CrLfLineEndings_areHandled()
    {
        Assert.Equal(["A", "B"], Titles("A\r\nB\r\n"));
    }

    [Fact]
    public void InternalWhitespaceRuns_areCollapsed()
    {
        var line = Assert.Single(ContentsParser.Parse("The   Dark\tHalf / Stephen    King"));

        Assert.Equal(new ContentsLine("The Dark Half", "Stephen King"), line);
    }

    [Fact]
    public void DuplicateTitles_keepTheFirst_ignoringCase()
    {
        var lines = ContentsParser.Parse("The Mist / King\nthe mist / Someone Else\nOther");

        Assert.Equal([new ContentsLine("The Mist", "King"), new ContentsLine("Other", null)], lines);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n  ")]
    public void NoText_givesNoLines(string? text)
    {
        Assert.Empty(ContentsParser.Parse(text));
    }
}
