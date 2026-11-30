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

        Assert.Equal(["exact", "near", "far", "unknown"], Keys(BookCandidateRanker.Rank([unknown, far, near, exact], Hints(year: 1963))));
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

    [Fact]
    public void Rank_OfNothing_IsEmpty() =>
        Assert.Empty(BookCandidateRanker.Rank([], Hints("Gollancz", 1963)));
}
