using BookTracker.Application;
using BookTracker.Application.Genres;
using NSubstitute;

namespace BookTracker.Tests.Application.Genres;

[Trait("Category", TestCategories.Unit)]
public class GenreMatcherTests
{
    private static readonly IReadOnlyList<GenrePickerOption> Genres =
    [
        new(1, "Fiction", null, null),
        new(2, "Mystery", 1, "Fiction"),
        new(3, "Romance", 1, "Fiction"),
        new(4, "Romanticism", null, null),
        new(5, "Reference", null, null),
        new(6, "Dictionaries", 5, "Reference"),
    ];

    [Fact]
    public void ExactName_matches()
    {
        Assert.Equal([5], GenreMatcher.MatchIds(["reference"], Genres));
    }

    [Fact]
    public void WordBoundedPhrase_matches_andIncludesTheParentAfterIt()
    {
        Assert.Equal([2, 1], GenreMatcher.MatchIds(["Detective and mystery stories, English"], Genres));
    }

    [Fact]
    public void Substring_isNotAMatch()
    {
        Assert.Equal([4], GenreMatcher.MatchIds(["Romanticism"], Genres));
        Assert.Empty(GenreMatcher.MatchIds(["Mysteries"], Genres));
    }

    [Fact]
    public void RepeatedMatchesAndSharedParents_appearOnce_inCandidateOrder()
    {
        var ids = GenreMatcher.MatchIds(["Romance novels", "Mystery", "Romance", "Fiction"], Genres);

        Assert.Equal([3, 1, 2], ids);
    }

    [Fact]
    public void NoCandidates_matchNothing()
    {
        Assert.Empty(GenreMatcher.MatchIds([], Genres));
    }

    [Theory]
    [InlineData("Quixote, Don (Fictitious character) -- Dictionaries", "Dictionaries", false)]
    [InlineData("English language -- Dictionaries", "Dictionaries", false)]
    [InlineData("Spanish language -- Dictionaries -- English", "Dictionaries", false)]
    [InlineData("Dictionaries", "Dictionaries", true)]
    [InlineData("Encyclopedias and dictionaries", "Encyclopedias", true)]
    [InlineData("Encyclopedias and dictionaries", "Dictionaries", true)]
    [InlineData("Atlases", "Atlases", true)]
    [InlineData("World atlases", "Atlases", true)]
    [InlineData("Space -- Science fiction", "Science Fiction", true)]
    public void ReferenceForms_matchOnlyAtTheHeadOfASubject(string subject, string genre, bool expected)
    {
        Assert.Equal(expected, GenreMatcher.FuzzyGenreMatch(subject, genre));
    }

    [Fact]
    public void FormSubdivisionOfAFictionSubject_doesNotGiveReference()
    {
        var ids = GenreMatcher.MatchIds(
            ["Fiction", "Quixote, Don (Fictitious character) -- Dictionaries"], Genres);

        Assert.Equal([1], ids);
    }

    [Fact]
    public async Task Handler_matchesAgainstTheGenreOptions()
    {
        var dispatcher = Substitute.For<IDispatcher>();
        dispatcher.Query(Arg.Any<GetGenreOptions>(), Arg.Any<CancellationToken>()).Returns(Genres);

        var ids = await new MatchGenresHandler(dispatcher).HandleAsync(new MatchGenres(["Dictionaries of slang"]));

        Assert.Equal([6, 5], ids);
    }

    [Fact]
    public async Task SubjectHandler_matchesEachSubjectOnItsOwn()
    {
        var dispatcher = Substitute.For<IDispatcher>();
        dispatcher.Query(Arg.Any<GetGenreOptions>(), Arg.Any<CancellationToken>()).Returns(Genres);

        var matched = await new MatchSubjectGenresHandler(dispatcher)
            .HandleAsync(new MatchSubjectGenres(["Romance novels", "Cookery"]));

        Assert.Equal(["Romance novels", "Cookery"], matched.Select(m => m.Subject));
        Assert.Equal([3, 1], matched[0].GenreIds);
        Assert.Empty(matched[1].GenreIds);
    }

    [Fact]
    public async Task SubjectHandler_withNoSubjects_skipsTheGenreQuery()
    {
        var dispatcher = Substitute.For<IDispatcher>();

        var matched = await new MatchSubjectGenresHandler(dispatcher).HandleAsync(new MatchSubjectGenres([]));

        Assert.Empty(matched);
        await dispatcher.DidNotReceiveWithAnyArgs().Query<IReadOnlyList<GenrePickerOption>>(default!, default);
    }

    [Fact]
    public async Task Handler_withNoCandidates_skipsTheGenreQuery()
    {
        var dispatcher = Substitute.For<IDispatcher>();

        var ids = await new MatchGenresHandler(dispatcher).HandleAsync(new MatchGenres([]));

        Assert.Empty(ids);
        await dispatcher.DidNotReceiveWithAnyArgs().Query<IReadOnlyList<GenrePickerOption>>(default!, default);
    }
}
