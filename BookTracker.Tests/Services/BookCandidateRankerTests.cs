using BookTracker.Web.Services;

namespace BookTracker.Tests.Services;

[Trait("Category", TestCategories.Unit)]
public class BookCandidateRankerTests
{
    private static BookSearchCandidate Candidate(
        string key, int? year = null, string? publisher = null, string title = "Mort", string author = "Terry Pratchett",
        int? earliest = null, int? latest = null) =>
        new(key, title, author, year, null, null, null,
            Publishers: publisher is null ? null : [publisher], EarliestEditionYear: earliest, LatestEditionYear: latest);

    private static BookCandidateHints Hints(string? publisher = null, int? year = null) =>
        new("Mort", "Terry Pratchett", publisher, year, null);

    private static string[] Keys(IEnumerable<BookSearchCandidate> ranked) => ranked.Select(c => c.WorkKey).ToArray();

    [Fact]
    public void Rank_PutsTheFlapsPublisherAndYearFirst()
    {
        var pan = Candidate("pan", 1978, "Pan Books");
        var corgi = Candidate("corgi", 1985, "Corgi");
        var gollancz = Candidate("gollancz", 1963, "Victor Gollancz Ltd");

        var ranked = BookCandidateRanker.Rank([corgi, pan, gollancz], Hints("Gollancz", 1963));

        Assert.Equal(["gollancz", "pan", "corgi"], Keys(ranked));
    }

    [Theory]
    [InlineData("GOLLANCZ")]
    [InlineData("Victor Gollancz, Ltd.")]
    [InlineData("Gollancz Limited")]
    [InlineData("The Gollancz Co.")]
    public void Rank_MatchesPublishersAfterNormalising(string hint)
    {
        var other = Candidate("other", 1963, "Pan Books");
        var match = Candidate("match", 1963, "Victor Gollancz & Co. Ltd");

        Assert.Equal("match", BookCandidateRanker.Rank([other, match], Hints(hint)).First().WorkKey);
    }

    [Fact]
    public void Rank_WithoutAPublisher_OrdersByYearCloseness()
    {
        var far = Candidate("far", 1990);
        var near = Candidate("near", 1965);
        var exact = Candidate("exact", 1963);
        var unknown = Candidate("unknown");

        Assert.Equal(["exact", "near", "unknown", "far"], Keys(BookCandidateRanker.Rank([unknown, far, near, exact], Hints(year: 1963))));
    }

    [Fact]
    public void Rank_PutsAnUndatedCandidateAheadOfOneFarFromThePhotosYear()
    {
        var farOff = Candidate("far", 1924);
        var unknown = Candidate("unknown");
        var exact = Candidate("exact", 1963);

        Assert.Equal(["exact", "unknown", "far"], Keys(BookCandidateRanker.Rank([farOff, unknown, exact], Hints(year: 1963))));
    }

    [Theory]
    [InlineData(1963 - BookCandidateRanker.UndatedYearWindow, new[] { "dated", "unknown" })]
    [InlineData(1963 + BookCandidateRanker.UndatedYearWindow, new[] { "dated", "unknown" })]
    [InlineData(1963 + BookCandidateRanker.UndatedYearWindow + 1, new[] { "unknown", "dated" })]
    public void Rank_PlacesAnUndatedCandidateAtTheWindowsEdge(int datedYear, string[] expected)
    {
        var unknown = Candidate("unknown");
        var dated = Candidate("dated", datedYear);

        Assert.Equal(expected, Keys(BookCandidateRanker.Rank([unknown, dated], Hints(year: 1963))));
    }

    [Fact]
    public void Rank_WithoutAYearHint_LeavesAnUndatedCandidateWhereItWas()
    {
        var unknown = Candidate("unknown");
        var dated = Candidate("dated", 1990);

        Assert.Equal(["unknown", "dated"], Keys(BookCandidateRanker.Rank([unknown, dated], Hints())));
    }

    [Fact]
    public void Rank_PrefersANarrowSpanOverAWideOneContainingTheYear()
    {
        var wide = Candidate("wide", 1950, earliest: 1950, latest: 1990);
        var exact = Candidate("exact", 1963);

        Assert.Equal(["exact", "wide"], Keys(BookCandidateRanker.Rank([wide, exact], Hints(year: 1963))));
    }

    [Fact]
    public void Rank_TitleFitOutranksPublisherAndYear()
    {
        var wrong = Candidate("wrong", 1963, "Victor Gollancz Ltd", title: "Sourcery");
        var right = Candidate("right", 1985, "Corgi");

        Assert.Equal(["right", "wrong"], Keys(BookCandidateRanker.Rank([wrong, right], Hints("Gollancz", 1963))));
    }

    [Fact]
    public void Rank_WithNoHints_KeepsTheInputOrder()
    {
        var list = new[] { Candidate("a", 1990), Candidate("b", 1963), Candidate("c", 1978) };

        var ranked = BookCandidateRanker.Rank(list, new BookCandidateHints(null, null, null, null, null));

        Assert.Equal(["a", "b", "c"], Keys(ranked));
    }

    private static BookSearchCandidate Edition(string key, int year, string publisher, int? number = null, string? format = null) =>
        new("/works/OL1W", "Mort", "Terry Pratchett", 1987, null, null, null,
            Publishers: [publisher], EarliestEditionYear: year, LatestEditionYear: year,
            EditionKey: key, Format: format, EditionNumber: number);

    [Fact]
    public void Rank_OfEditionCandidates_PutsTheFlaps1963HouseEditionAboveLaterPrintings()
    {
        var eighties = Edition("e80", 1985, "Corgi");
        var seventies = Edition("e70", 1978, "Pan Books");
        var house = Edition("e63", 1963, "Victor Gollancz Ltd");

        var ranked = BookCandidateRanker.Rank([eighties, seventies, house], Hints("Gollancz", 1963));

        Assert.Equal(["e63", "e70", "e80"], ranked.Select(c => c.EditionKey));
    }

    [Fact]
    public void Rank_EditionNumberBreaksAYearTie()
    {
        var first = Edition("first", 1963, "Gollancz", number: 1);
        var second = Edition("second", 1963, "Gollancz", number: 2);
        var unnumbered = Edition("none", 1963, "Gollancz");

        var hints = new BookCandidateHints("Mort", "Terry Pratchett", "Gollancz", 1963, 2);

        Assert.Equal(["second", "first", "none"], BookCandidateRanker.Rank([first, unnumbered, second], hints).Select(c => c.EditionKey));
        Assert.Equal(["first", "none", "second"], BookCandidateRanker.Rank([first, unnumbered, second], Hints("Gollancz", 1963)).Select(c => c.EditionKey));
    }

    [Fact]
    public void Rank_FormatBreaksAnEditionNumberTie()
    {
        var paper = Edition("paper", 1963, "Gollancz", format: "Paperback");
        var hard = Edition("hard", 1963, "Gollancz", format: "Hardcover");
        var hints = Hints("Gollancz", 1963) with { Format = BookTracker.Data.Models.BookFormat.Hardcover };

        Assert.Equal(["hard", "paper"], BookCandidateRanker.Rank([paper, hard], hints).Select(c => c.EditionKey));
    }

    [Theory]
    [InlineData("Pratchett, Terry")]
    [InlineData("Terry Pratchett")]
    public void Rank_ReordersASurnameFirstAuthor(string author)
    {
        var other = Candidate("other", author: "Someone Else");
        var match = Candidate("match");

        var ranked = BookCandidateRanker.Rank([other, match], new BookCandidateHints("Mort", author, null, null, null));

        Assert.Equal("match", ranked[0].WorkKey);
    }

    [Fact]
    public void Rank_AShortTitleOnlyPartlyMatchesAtWholeWords()
    {
        var littleWomen = Candidate("women", title: "Little Women", author: "Louisa May Alcott");
        var it = Candidate("it", title: "It Follows", author: "Someone");

        var ranked = BookCandidateRanker.Rank([littleWomen, it], new BookCandidateHints("It", null, null, null, null));

        Assert.Equal(["it", "women"], Keys(ranked));
    }

    [Theory]
    [InlineData("1st ed.", 1)]
    [InlineData("2nd edition", 2)]
    [InlineData("Third Edition", 3)]
    [InlineData("first edition", 1)]
    [InlineData("10th printing", 10)]
    [InlineData("Revised edition", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void EditionStatementParser_ReadsOrdinals(string? statement, int? expected) =>
        Assert.Equal(expected, EditionStatementParser.ParseNumber(statement));

    // Drew's title page: "Tennyson", "Selected Poems", chosen and edited by Michael
    // Millgate, Oxford University Press, 1963. No author is printed.
    private static readonly BookCandidateHints Tennyson = new(
        "Tennyson", "Michael Millgate", "Oxford University Press", 1963, null,
        Subtitle: "Selected Poems", Contributors: ["Michael Millgate"]);

    [Fact]
    public void Rank_PutsTheEditedSelectionFirstAmongUndatedTennysonRows()
    {
        var poems = Candidate("poems", title: "Poems", author: "Alfred Tennyson");
        var plain = Candidate("plain", title: "Tennyson", author: "Alfred Lord Tennyson");
        var selected = Candidate("selected", title: "Tennyson: Selected Poems", author: "Alfred Tennyson");
        var millgate = new BookSearchCandidate("millgate", "Tennyson", "Alfred Tennyson", null, null, null, null,
            Subtitle: "selected poems; chosen and edited by Michael Millgate");

        var ranked = BookCandidateRanker.Rank([poems, plain, selected, millgate], Tennyson);

        Assert.Equal("millgate", ranked[0].WorkKey);
    }

    [Theory]
    [InlineData("Tennyson: Selected Poems", null)]
    [InlineData("Tennyson", "Selected Poems")]
    [InlineData("Selected Poems of Tennyson", null)]
    public void Rank_ATitleHoldingTheTitleAndSubtitleFitsExactly(string title, string? subtitle)
    {
        // The editor gives no author point here, so only the title tier tells the rows apart.
        var hints = Tennyson with { Author = null, Contributors = null };
        var partial = Candidate("partial", title: "Tennyson and His Friends", author: "Someone");
        var full = new BookSearchCandidate("full", title, "Someone", null, null, null, null, Subtitle: subtitle);

        Assert.Equal(["full", "partial"], Keys(BookCandidateRanker.Rank([partial, full], hints)));
    }

    [Theory]
    [InlineData("Tennyson: Selected Poems Chosen and Edited by Michael Millgate", "Alfred Tennyson")]
    [InlineData("Tennyson: Selected Poems", "Alfred Tennyson, Michael Millgate")]
    [InlineData("Tennyson: Selected Poems", "Millgate, Michael")]
    public void Rank_AnyCreditedSurnameInTheTitleOrAuthorScoresTheAuthorFit(string title, string author)
    {
        var hints = Tennyson with { Author = null };
        var other = Candidate("other", title: "Tennyson: Selected Poems", author: "Alfred Tennyson");
        var named = Candidate("named", title: title, author: author);

        Assert.Equal(["named", "other"], Keys(BookCandidateRanker.Rank([other, named], hints)));
    }

    [Fact]
    public void Rank_ACreditedSurnameMatchesOnlyWholeWords()
    {
        var hints = new BookCandidateHints("Poems", null, null, null, null, Contributors: ["Ann Gate"]);
        var partWord = Candidate("part", title: "Poems", author: "Michael Millgate");
        var whole = Candidate("whole", title: "Poems", author: "Ann Gate");

        Assert.Equal(["whole", "part"], Keys(BookCandidateRanker.Rank([partWord, whole], hints)));
    }

    [Fact]
    public void Rank_OfNothing_IsEmpty() =>
        Assert.Empty(BookCandidateRanker.Rank([], Hints("Gollancz", 1963)));
}
