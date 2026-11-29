using BookTracker.Data.Models;
using BookTracker.Web.Services;

namespace BookTracker.Tests.Services;

[Trait("Category", TestCategories.Unit)]
public class SynopsisCleanerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n\t ")]
    [InlineData("<p> </p><br/>")]
    public void Clean_NothingLeft_ReturnsNull(string? raw) =>
        Assert.Null(SynopsisCleaner.Clean(raw));

    [Fact]
    public void Clean_PlainText_IsKept() =>
        Assert.Equal("A hobbit sets out.", SynopsisCleaner.Clean("A hobbit sets out."));

    [Fact]
    public void Clean_StripsTags_TurningBreaksAndParagraphsIntoLineBreaks() =>
        Assert.Equal(
            "First line\nsecond line\n\nNew paragraph with bold text.",
            SynopsisCleaner.Clean("<p>First line<br>second line</p><p class=\"x\">New paragraph with <b>bold</b> text.</p>"));

    [Fact]
    public void Clean_DecodesEntities() =>
        Assert.Equal("Tom & Jerry's <book>", SynopsisCleaner.Clean("Tom &amp; Jerry&#39;s &lt;book&gt;"));

    [Fact]
    public void Clean_CollapsesSpacesAndLimitsBlankLines() =>
        Assert.Equal(
            "One two three\n\nFour",
            SynopsisCleaner.Clean("  One \t  two   three \r\n\r\n\r\n\r\n  Four  "));

    [Fact]
    public void Clean_ExactlyAtTheLimit_IsNotCut()
    {
        var text = new string('a', SynopsisRules.MaxLength);

        Assert.Equal(text, SynopsisCleaner.Clean(text));
    }

    [Fact]
    public void Clean_OverTheLimit_CutsAtAWordBoundaryWithAnEllipsis()
    {
        var text = string.Join(' ', Enumerable.Repeat("word", 1500));

        var cleaned = SynopsisCleaner.Clean(text)!;

        Assert.True(cleaned.Length <= SynopsisRules.MaxLength);
        Assert.EndsWith("word…", cleaned);
        Assert.DoesNotContain("wor…", cleaned);
    }

    [Fact]
    public void Clean_OverTheLimitWithNoSpaces_StillFitsTheLimit()
    {
        var cleaned = SynopsisCleaner.Clean(new string('a', SynopsisRules.MaxLength + 50))!;

        Assert.Equal(SynopsisRules.MaxLength, cleaned.Length);
        Assert.EndsWith("…", cleaned);
    }
}
