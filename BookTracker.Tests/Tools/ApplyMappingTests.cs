using BookTracker.Data.Models;
using BookTracker.Tools.SetImport;

namespace BookTracker.Tests;

// Unit tests for turning a validated set file into the apply command.
[Trait("Category", TestCategories.Unit)]
public class ApplyMappingTests
{
    private static readonly SeriesSpec Series =
        new("Test Set", SeriesType.Series, 3, null, "Press", BookFormat.Hardcover, BookCategory.Fiction, BookCondition.Good);

    [Theory]
    [InlineData("2021", 2021, 1, 1, DatePrecision.Year)]
    [InlineData("2021-04", 2021, 4, 1, DatePrecision.Month)]
    [InlineData("2021-04-14", 2021, 4, 14, DatePrecision.Day)]
    public void Published_keepsThePrecisionGiven(string text, int y, int m, int d, DatePrecision precision) =>
        Assert.Equal((new DateOnly(y, m, d), precision), ApplyMapping.Published(text));

    [Fact]
    public void VolumeWithoutWorks_getsOneWorkTitledLikeTheBook()
    {
        var volume = new VolumeSpec(1, "Book One", "Sub", true, null, null, null, null,
            [new ContributorSpec("Ann", AuthorRole.Author)], [], ["a", "b"]);

        var command = ApplyMapping.ToCommand(new SetSpec(Series, [volume]));

        var mapped = Assert.Single(command.Volumes);
        Assert.Equal(BookCondition.Good, mapped.Condition);
        Assert.Equal("a\nb", mapped.Notes);
        var work = Assert.Single(mapped.Works);
        Assert.Equal(("Book One", "Sub"), (work.Title, work.Subtitle));
        Assert.Equal("Ann", Assert.Single(work.Contributors).Name);
    }

    [Fact]
    public void VolumeWithWorks_keepsThemInOrder_andItsOwnCondition()
    {
        var volume = new VolumeSpec(2, "Double", null, true, BookCondition.Fine, null, null, null, [],
            [new WorkSpec("First", null, [new ContributorSpec("Ann", AuthorRole.Author)], 1984),
             new WorkSpec("Second", null, [new ContributorSpec("Bo", AuthorRole.Illustrator)], null)], []);

        var mapped = Assert.Single(ApplyMapping.ToCommand(new SetSpec(Series, [volume])).Volumes);

        Assert.Equal(BookCondition.Fine, mapped.Condition);
        Assert.Null(mapped.Notes);
        Assert.Equal(["First", "Second"], mapped.Works.Select(w => w.Title));
        Assert.Equal(1984, mapped.Works[0].FirstPublished);
    }
}
