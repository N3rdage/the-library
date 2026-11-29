using BookTracker.Application.Tidy.Synopsis;

namespace BookTracker.Tests.Application.Tidy.Synopsis;

// The cheap "looks messy" check that decides which catalogue synopses cost a
// model call.
[Trait("Category", TestCategories.Unit)]
public class SynopsisMessRulesTests
{
    [Theory]
    [InlineData("Death takes an apprentice.")]
    [InlineData("Mort becomes Death's apprentice. Things go wrong!")]
    [InlineData("Is anyone there?")]
    [InlineData("He said, \"Hello.\"")]
    [InlineData("A story (of sorts).")]
    public void CleanText_isNotMessy(string text)
    {
        Assert.False(SynopsisMessRules.LooksMessy(text));
        Assert.Empty(SynopsisMessRules.Check(text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankText_isNotMessy(string? text) => Assert.False(SynopsisMessRules.LooksMessy(text));

    [Theory]
    [InlineData("<p>Death takes an apprentice.</p>")]
    [InlineData("Death takes an apprentice.<br/>")]
    [InlineData("Death &amp; his apprentice.")]
    [InlineData("Death&#39;s apprentice.")]
    public void Markup_isFlagged(string text) =>
        Assert.Contains(SynopsisMess.Markup, SynopsisMessRules.Check(text));

    [Fact]
    public void ALessThanSignInProse_isNotMarkup() =>
        Assert.DoesNotContain(SynopsisMess.Markup, SynopsisMessRules.Check("He had < 3 days left."));

    [Theory]
    [InlineData("\"A triumph!\" — The Times. Death takes an apprentice.")]
    [InlineData("Death takes an apprentice. “Hilarious and wise.” – Neil Gaiman")]
    [InlineData("\"Unmissable\" - Guardian. Death takes an apprentice.")]
    public void ReviewQuote_isFlagged(string text) =>
        Assert.Contains(SynopsisMess.ReviewQuote, SynopsisMessRules.Check(text));

    [Theory]
    [InlineData("The international bestseller. Death takes an apprentice.")]
    [InlineData("Now a major motion picture. Death takes an apprentice.")]
    [InlineData("From the author of Guards! Guards! comes a new tale.")]
    [InlineData("PRAISE FOR MORT: it is good.")]
    public void MarketingCopy_isFlagged(string text) =>
        Assert.Contains(SynopsisMess.MarketingCopy, SynopsisMessRules.Check(text));

    [Theory]
    [InlineData("Death takes an apprentice...")]
    [InlineData("Death takes an apprentice…")]
    [InlineData("Death takes an apprentice and then the")]
    public void Truncation_isFlagged(string text) =>
        Assert.Contains(SynopsisMess.Truncated, SynopsisMessRules.Check(text));

    [Fact]
    public void LongText_isFlagged()
    {
        var text = string.Concat(Enumerable.Repeat("Death takes an apprentice. ", 60)).Trim();
        Assert.True(text.Length > SynopsisMessRules.LongLength);

        Assert.Equal([SynopsisMess.TooLong], SynopsisMessRules.Check(text));
    }

    [Fact]
    public void Check_listsEverySignInOrder()
    {
        var text = "<b>Bestseller!</b> \"A triumph!\" — The Times. Death takes an apprentice and";

        Assert.Equal(
            [SynopsisMess.Markup, SynopsisMess.ReviewQuote, SynopsisMess.MarketingCopy, SynopsisMess.Truncated],
            SynopsisMessRules.Check(text));
    }
}
