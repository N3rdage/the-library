using BookTracker.Application.Tidy.Works;

namespace BookTracker.Tests.Application.Tidy.Works;

[Trait("Category", TestCategories.Unit)]
public class NearTitleMatchTests
{
    [Theory]
    [InlineData("Teh Island of Doctor Death and Other Stories", "The Island of Doctor Death and Other Stories")]
    [InlineData("The Island of Doctor Death", "The Island of Doctor Deth")]
    [InlineData("The Island of Doctor Death", "The Island of Doctor Deathh")]
    [InlineData("The Island of Doctor Death and Other Stories", "The Island of Doctr Deth and Other Stories")]
    public void Near_whenOneOrTwoEditsOnALongTitle(string a, string b)
    {
        Assert.True(NearTitleMatch.IsNearTitle(a, b));
        Assert.True(NearTitleMatch.IsNearTitle(b, a));
    }

    [Theory]
    [InlineData("The Rats", "The Cats")]
    [InlineData("Gramma", "Gramna")]
    [InlineData("The Mist", "The Mint")]
    [InlineData("Part 1 of the Story", "Part 2 of the Story")]
    [InlineData("The Mist", "the mist!")]
    [InlineData("", "The Mist Again")]
    public void NotNear(string a, string b) => Assert.False(NearTitleMatch.IsNearTitle(a, b));

    [Fact]
    public void Authors_mustAgree_unlessEitherIsMissing()
    {
        const string a = "Teh Island of Doctor Death";
        const string b = "The Island of Doctor Death";

        Assert.True(NearTitleMatch.IsNear(a, "Gene Wolfe", b, "gene wolfe"));
        Assert.False(NearTitleMatch.IsNear(a, "Gene Wolfe", b, "Stephen King"));
        Assert.True(NearTitleMatch.IsNear(a, null, b, "Stephen King"));
        Assert.True(NearTitleMatch.IsNear(a, "Gene Wolfe", b, ""));
    }

    [Theory]
    [InlineData("kitten", "sitting", 3)]
    [InlineData("teh", "the", 1)]
    [InlineData("", "abc", 3)]
    public void Distance_countsAdjacentTranspositionsAsOne(string a, string b, int expected) =>
        Assert.Equal(expected, NearTitleMatch.Distance(a, b));
}
