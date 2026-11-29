using BookTracker.Web.Services;

namespace BookTracker.Tests.Services;

[Trait("Category", TestCategories.Unit)]
public class ContentsSuggestionParserTests
{
    [Fact]
    public void WellFormed_ReadsEveryEntryAndTheReasoning()
    {
        var result = SharedParsers.ParseContentsSuggestion("""
            {"works":[
              {"title":"The Mist","author":"Stephen King","year":1980,"confidence":85,"note":"Novella."},
              {"title":"Gramma","author":null,"confidence":40}],
             "reasoning":"Skeleton Crew."}
            """);

        Assert.Equal(
            [new ContentsEntry("The Mist", "Stephen King", 1980, 85, "Novella."), new ContentsEntry("Gramma", null, null, 40, null)],
            result.Entries);
        Assert.Equal("Skeleton Crew.", result.Reasoning);
    }

    [Fact]
    public void CodeFences_AreStripped()
    {
        var result = SharedParsers.ParseContentsSuggestion("```json\n{\"works\":[{\"title\":\"A\",\"confidence\":10}],\"reasoning\":\"r\"}\n```");

        Assert.Equal("A", Assert.Single(result.Entries).Title);
    }

    [Fact]
    public void Confidence_IsClamped_AndMissingMeansZero()
    {
        var result = SharedParsers.ParseContentsSuggestion("""{"works":[{"title":"A","confidence":250},{"title":"B","confidence":-5},{"title":"C"}]}""");

        Assert.Equal([100, 0, 0], result.Entries.Select(e => e.Confidence));
        Assert.Equal("", result.Reasoning);
    }

    [Fact]
    public void BlankTitles_AreDropped_AndTitlesTrimmed()
    {
        var result = SharedParsers.ParseContentsSuggestion("""{"works":[{"title":"  "},{"confidence":5},{"title":"  Real  ","author":" "}]}""");

        var entry = Assert.Single(result.Entries);
        Assert.Equal(("Real", null), (entry.Title, entry.Author));
    }

    [Fact]
    public void Entries_AreCappedAtSixty()
    {
        var works = string.Join(",", Enumerable.Range(1, 70).Select(i => $$"""{"title":"T{{i}}","confidence":1}"""));

        var result = SharedParsers.ParseContentsSuggestion($$"""{"works":[{{works}}]}""");

        Assert.Equal(60, result.Entries.Count);
    }

    [Fact]
    public void Garbage_GivesNoEntries_AndSaysSo()
    {
        var result = SharedParsers.ParseContentsSuggestion("not json at all");

        Assert.Empty(result.Entries);
        Assert.StartsWith("Could not parse AI response", result.Reasoning);
    }
}
