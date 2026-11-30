using BookTracker.Web.Components.Shared;
using BookTracker.Web.Services;
using Bunit;

namespace BookTracker.Tests.Components;

// A search candidate on Add book shows enough about the work's editions to tell
// look-alikes apart before taking one, and links to its Open Library page in a
// new tab (backlog #666).
[Trait("Category", TestCategories.Component)]
public class BookSearchCandidateRowTests : ComponentTestBase
{
    private static BookSearchCandidate Candidate(
        IReadOnlyList<string>? publishers = null,
        int? earliest = null,
        int? latest = null,
        int? editionCount = null,
        string? subtitle = null) => new(
        WorkKey: "/works/OL1W",
        Title: "The Colour of Magic",
        Author: "Terry Pratchett",
        FirstPublishYear: 1983,
        EditionCount: editionCount,
        CoverUrl: null,
        OpenLibraryUrl: "https://openlibrary.org/works/OL1W/editions",
        Subtitle: subtitle,
        Publishers: publishers,
        EarliestEditionYear: earliest,
        LatestEditionYear: latest);

    [Fact]
    public void Row_showsSubtitleEditionsAndPublishers()
    {
        var row = Render<BookSearchCandidateRow>(p => p
            .Add(x => x.Candidate, Candidate(
                publishers: ["Colin Smythe", "Corgi", "Harper", "Gollancz", "Doubleday"],
                earliest: 1983, latest: 2014, editionCount: 90,
                subtitle: "A Discworld Novel")));

        Assert.Equal("A Discworld Novel", row.Find("[data-test=candidate-subtitle]").TextContent);
        Assert.Equal("90 editions, 1983 to 2014", row.Find("[data-test=candidate-editions]").TextContent);
        Assert.Equal("Colin Smythe, Corgi, Harper and 2 more", row.Find("[data-test=candidate-publishers]").TextContent);
    }

    [Fact]
    public void Row_linksToTheOpenLibraryPageInANewTab()
    {
        var row = Render<BookSearchCandidateRow>(p => p.Add(x => x.Candidate, Candidate()));

        var link = row.Find("a[href='https://openlibrary.org/works/OL1W/editions']");
        Assert.Equal("_blank", link.GetAttribute("target"));
    }

    [Fact]
    public void Row_fromAnotherCatalogue_namesItsSourceInsteadOfAnOpenLibraryLink()
    {
        var candidate = Candidate() with { OpenLibraryUrl = null, EditionKey = "gb:abc", Source = "Google Books" };
        var row = Render<BookSearchCandidateRow>(p => p.Add(x => x.Candidate, candidate));

        Assert.Equal("From Google Books", row.Find("[data-test=candidate-source]").TextContent.Trim());
        Assert.Empty(row.FindAll("a"));
    }

    [Fact]
    public void Row_fromOpenLibrary_showsNoSourceCaption()
    {
        var row = Render<BookSearchCandidateRow>(p => p.Add(x => x.Candidate, Candidate()));

        Assert.Empty(row.FindAll("[data-test=candidate-source]"));
    }

    [Fact]
    public void Row_withNothingAboutEditions_showsNoEditionOrPublisherLines()
    {
        var row = Render<BookSearchCandidateRow>(p => p.Add(x => x.Candidate, Candidate()));

        Assert.Empty(row.FindAll("[data-test=candidate-subtitle]"));
        Assert.Empty(row.FindAll("[data-test=candidate-editions]"));
        Assert.Empty(row.FindAll("[data-test=candidate-publishers]"));
    }

    [Fact]
    public void UseThis_invokesTheCallback()
    {
        var used = false;
        var row = Render<BookSearchCandidateRow>(p => p
            .Add(x => x.Candidate, Candidate())
            .Add(x => x.OnUse, () => used = true));

        row.Find("button").Click();

        Assert.True(used);
    }

    [Theory]
    [InlineData(1, null, null, "1 edition")]
    [InlineData(4, 1990, 1990, "4 editions, 1990")]
    [InlineData(null, 1965, 2010, "Published 1965 to 2010")]
    [InlineData(0, null, null, null)]
    [InlineData(null, null, null, null)]
    public void EditionsLine_combinesCountAndYears(int? count, int? earliest, int? latest, string? expected)
    {
        Assert.Equal(expected, BookSearchCandidateRow.EditionsLine(Candidate(editionCount: count, earliest: earliest, latest: latest)));
    }

    private static BookSearchCandidate Edition(string? format = "Hardcover", string? statement = "1st edition", int? year = 1963) =>
        Candidate(publishers: ["Gollancz", "Corgi"], earliest: year, latest: year, editionCount: 9) with
        {
            EditionKey = "/books/OL1M",
            Format = format,
            EditionStatement = statement,
        };

    [Fact]
    public void Row_ofAnEdition_showsOneEditionLine_andNotTheEditionsCountOrPublishers()
    {
        var row = Render<BookSearchCandidateRow>(p => p.Add(x => x.Candidate, Edition()));

        Assert.Equal("Gollancz · 1963 · Hardcover · 1st edition", row.Find("[data-test=candidate-edition]").TextContent);
        Assert.Empty(row.FindAll("[data-test=candidate-editions]"));
        Assert.Empty(row.FindAll("[data-test=candidate-publishers]"));
    }

    [Fact]
    public void EditionLine_omitsMissingParts()
    {
        Assert.Equal("Gollancz · 1963", BookSearchCandidateRow.EditionLine(Edition(format: null, statement: " ")));
        var bare = Candidate() with { EditionKey = "/books/OL1M" };
        Assert.Null(BookSearchCandidateRow.EditionLine(bare));
    }

    [Fact]
    public void PublishersLine_namesUpToThreeWithoutACount()
    {
        Assert.Equal("Corgi, Harper, Gollancz", BookSearchCandidateRow.PublishersLine(["Corgi", "Harper", "Gollancz"]));
        Assert.Null(BookSearchCandidateRow.PublishersLine([]));
        Assert.Null(BookSearchCandidateRow.PublishersLine(null));
    }
}
