using BookTracker.Web.Services;

namespace BookTracker.Tests.Services;

[Trait("Category", TestCategories.Unit)]
public class ContentsPageParserTests
{
    [Fact]
    public void WellFormed_ReadsTheLinesInOrder_WithTheChapterFlag()
    {
        var reading = SharedParsers.ParseContentsPageReading("""
            ```json
            {"looks_like_chapters": true,
             "entries": [
               {"title": "Orchard of Salt", "author": "Ada Fenwick", "unreadable": false},
               {"title": "Glass Weather", "author": null, "unreadable": false}]}
            ```
            """);

        Assert.NotNull(reading);
        Assert.True(reading.LooksLikeChapters);
        Assert.Equal(
            [new ContentsPageLine("Orchard of Salt", "Ada Fenwick", false), new ContentsPageLine("Glass Weather", null, false)],
            reading.Lines);
    }

    [Fact]
    public void AnUnreadableLine_KeepsItsPartialTitle_AndNoAuthor()
    {
        var reading = SharedParsers.ParseContentsPageReading("""
            {"entries": [{"title": "Tide Ta", "author": "Ada Fenwick", "unreadable": true},
                         {"title": "", "unreadable": true}]}
            """);

        Assert.NotNull(reading);
        Assert.False(reading.LooksLikeChapters);
        Assert.Equal(
            [new ContentsPageLine("Tide Ta", null, true), new ContentsPageLine("", null, true)],
            reading.Lines);
    }

    [Fact]
    public void ALineWithNoTitle_ThatIsNotUnreadable_IsDropped()
    {
        var reading = SharedParsers.ParseContentsPageReading("""
            {"entries": [{"title": null, "author": "Ada Fenwick"}, {"title": "Orchard of Salt"}]}
            """);

        Assert.Equal([new ContentsPageLine("Orchard of Salt", null, false)], reading!.Lines);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"looks_like_chapters": false}""")]
    [InlineData("""{"entries": []}""")]
    public void NoUsableLine_IsNull(string text) =>
        Assert.Null(SharedParsers.ParseContentsPageReading(text));
}
