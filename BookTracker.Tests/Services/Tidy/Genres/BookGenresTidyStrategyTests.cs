using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Genres;
using BookTracker.Data.Models;
using BookTracker.Tests.Application.Tidy.Genres;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy;
using BookTracker.Web.Services.Tidy.Genres;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Services.Tidy.Genres;

// Unit tests for the BookGenres strategy with the dispatcher and the AI faked.
[Trait("Category", TestCategories.Unit)]
public class BookGenresTidyStrategyTests
{
    private const int Fantasy = BookGenreRulesTests.Fantasy;
    private const int HighFantasy = BookGenreRulesTests.HighFantasy;
    private const int History = BookGenreRulesTests.History;
    private const int Grimdark = BookGenreRulesTests.Grimdark;

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IAIAssistantService _ai = Substitute.For<IAIAssistantService>();
    private readonly BookGenresTidyStrategy _strategy;

    public BookGenresTidyStrategyTests()
    {
        _dispatcher.Query(Arg.Any<GetTidyGenreTaxonomy>(), Arg.Any<CancellationToken>())
            .Returns(BookGenreRulesTests.Taxonomy.Values.ToList());
        _dispatcher.Query(Arg.Any<GetBookIdsWithWaitingProposal>(), Arg.Any<CancellationToken>())
            .Returns(new HashSet<int>());
        _strategy = new BookGenresTidyStrategy(_dispatcher, _ai);
    }

    private void StubBook(bool nonFiction, params WorkGenres[] works) =>
        _dispatcher.Query(Arg.Is<GetBookGenres>(q => q.BookId == 12), Arg.Any<CancellationToken>())
            .Returns(new BookGenreDetail(12, "Dune", nonFiction, "A subtitle", "Frank Herbert", "Spice and sand.", 1965, "Dune Chronicles", "1", works));

    private void StubAi(string reasoning, params string[] names) =>
        _ai.SuggestBookGenresAsync(Arg.Any<BookGenresSuggestBook>(), Arg.Any<CancellationToken>())
            .Returns(new GenreSuggestionResult(names, reasoning));

    [Fact]
    public void Kind_isBookGenres() => Assert.Equal(TidyProposalKind.BookGenres, _strategy.Kind);

    [Fact]
    public async Task GetBookIds_putsFlaggedBooksFirst_thenTheRest_eachById()
    {
        _dispatcher.Query(Arg.Any<GetBookGenreOverview>(), Arg.Any<CancellationToken>()).Returns(new BookGenreOverviewRow[]
        {
            new(1, false, [new(10, [Fantasy])]),               // fine
            new(2, false, [new(20, [])]),                      // no genre
            new(3, false, [new(30, [HighFantasy])]),           // fine
            new(4, true, [new(40, [History, HighFantasy])]),   // fiction genre on non-fiction
            new(5, false, [new(50, [Fantasy, HighFantasy])]),  // parent beside child
        });

        var ids = await _strategy.GetBookIdsAsync(CancellationToken.None);

        Assert.Equal([2, 4, 5, 1, 3], ids);
    }

    [Fact]
    public async Task GetBookIds_leavesOutBooksWithAWaitingAuthorGenreSpreadProposal_flaggedOrNot()
    {
        _dispatcher.Query(Arg.Any<GetBookGenreOverview>(), Arg.Any<CancellationToken>()).Returns(new BookGenreOverviewRow[]
        {
            new(1, false, [new(10, [Fantasy])]),   // fine
            new(2, false, [new(20, [])]),          // flagged, waiting
            new(3, false, [new(30, [Fantasy])]),   // fine, waiting
            new(4, false, [new(40, [])]),          // flagged
            new(5, false, [new(50, [Fantasy])]),   // fine
        });
        _dispatcher.Query(Arg.Is<GetBookIdsWithWaitingProposal>(q => q.Kind == TidyProposalKind.AuthorGenreSpread), Arg.Any<CancellationToken>())
            .Returns(new HashSet<int> { 2, 3 });

        var ids = await _strategy.GetBookIdsAsync(CancellationToken.None);

        Assert.Equal([4, 1, 5], ids);
    }

    [Fact]
    public async Task Examine_flaggedBook_oneAiCall_proposesTheSuggestedGenres()
    {
        StubBook(false, new WorkGenres(100, []));
        StubAi("A desert epic.", "High (Epic) Fantasy");

        var proposals = await _strategy.ExamineAsync(12, CancellationToken.None);

        var proposal = Assert.Single(proposals);
        Assert.Equal((TidyProposalKind.BookGenres, "book:12", "Dune"), (proposal.Kind, proposal.SubjectKey, proposal.SubjectLabel));
        Assert.Null(proposal.CurrentValue);
        Assert.Equal("High (Epic) Fantasy", proposal.ProposedValue);
        Assert.Equal("""{"works":[{"workId":100,"genreIds":[2]}]}""", proposal.Payload);
        Assert.Contains("no genre", proposal.Reason);
        Assert.Contains("A desert epic.", proposal.Reason);
        Assert.InRange(proposal.Confidence, 0, 100);
        await _ai.Received(1).SuggestBookGenresAsync(Arg.Any<BookGenresSuggestBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_passesTheBooksFactsToTheAi()
    {
        StubBook(false, new WorkGenres(100, [Fantasy, HighFantasy]));
        StubAi("Same.", "Fantasy", "High (Epic) Fantasy");

        await _strategy.ExamineAsync(12, CancellationToken.None);

        await _ai.Received(1).SuggestBookGenresAsync(
            Arg.Is<BookGenresSuggestBook>(b => b.Title == "Dune" && b.Subtitle == "A subtitle" && b.Author == "Frank Herbert"
                && b.Synopsis == "Spice and sand." && b.FirstPublishedYear == 1965
                && b.SeriesName == "Dune Chronicles" && b.SeriesPosition == "1"
                && b.CurrentGenres.SequenceEqual(new[] { "Fantasy", "High (Epic) Fantasy" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_ruleOnlyChange_namesTheRemovalInPlainWords_withoutTheAiReasoning()
    {
        StubBook(false, new WorkGenres(100, [Fantasy, HighFantasy]));
        StubAi("The currently assigned genres are accurate and appropriate.", "Fantasy", "High (Epic) Fantasy");

        var proposal = Assert.Single(await _strategy.ExamineAsync(12, CancellationToken.None));

        Assert.Equal("Removes Fantasy: High (Epic) Fantasy is one of its sub-genres, so Fantasy is implied.", proposal.Reason);
    }

    [Fact]
    public async Task Examine_ruleOnlyChange_whenTheAiSuggestsNothing_hasNoAiProse()
    {
        StubBook(false, new WorkGenres(100, [Fantasy, Grimdark, HighFantasy]));
        StubAi("I do not know this book.");

        var proposal = Assert.Single(await _strategy.ExamineAsync(12, CancellationToken.None));

        Assert.Equal(
            "Removes Fantasy: High (Epic) Fantasy is one of its sub-genres, so Fantasy is implied. "
            + "Removes High (Epic) Fantasy: Grimdark is one of its sub-genres, so High (Epic) Fantasy is implied.",
            proposal.Reason);
    }

    [Fact]
    public async Task Examine_aiChangesTheSet_reasonIsTheAisReasoning()
    {
        StubBook(false, new WorkGenres(100, [Fantasy, HighFantasy]));
        StubAi("It is a grim war epic.", "Grimdark");

        var proposal = Assert.Single(await _strategy.ExamineAsync(12, CancellationToken.None));

        Assert.Contains("It is a grim war epic.", proposal.Reason);
        Assert.DoesNotContain("Removes", proposal.Reason);
    }

    [Fact]
    public async Task Examine_aiChangesTheSet_withBlankReasoning_fallsBack()
    {
        StubBook(false, new WorkGenres(100, []));
        StubAi("  ", "Grimdark");

        var proposal = Assert.Single(await _strategy.ExamineAsync(12, CancellationToken.None));

        Assert.Equal("Found no genre. Suggested by the AI.", proposal.Reason);
    }

    [Fact]
    public async Task Examine_aiKnowsNothingOfAnUnflaggedBook_proposesNothing()
    {
        StubBook(false, new WorkGenres(100, [Fantasy]));
        StubAi("I do not know this book and nothing settles its genre.");

        Assert.Empty(await _strategy.ExamineAsync(12, CancellationToken.None));
    }

    [Fact]
    public async Task Examine_crimeAuthorsBookWithNoSynopsis_aiReturnsNothing_addsNoGenreOnTheAuthorsName()
    {
        _dispatcher.Query(Arg.Is<GetBookGenres>(q => q.BookId == 12), Arg.Any<CancellationToken>())
            .Returns(new BookGenreDetail(12, "The Children of Men", false, null, "P. D. James", null, null, null, null,
                [new WorkGenres(100, [])]));
        StubAi("I do not know this particular book, and no synopsis is given.");

        Assert.Empty(await _strategy.ExamineAsync(12, CancellationToken.None));
        await _ai.Received(1).SuggestBookGenresAsync(
            Arg.Is<BookGenresSuggestBook>(b => b.Author == "P. D. James" && b.Synopsis == null && b.FirstPublishedYear == null && b.SeriesName == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_dropsNamesNotInTheTaxonomy_andRepeats()
    {
        StubBook(false, new WorkGenres(100, []));
        StubAi("Reason.", "Space Opera", "grimdark", "Grimdark");

        var proposal = Assert.Single(await _strategy.ExamineAsync(12, CancellationToken.None));

        Assert.Equal("""{"works":[{"workId":100,"genreIds":[3]}]}""", proposal.Payload);
        Assert.Equal("Grimdark", proposal.ProposedValue);
    }

    [Fact]
    public async Task Examine_whenNothingIsInTheTaxonomy_andNothingToFix_proposesNothing()
    {
        StubBook(false, new WorkGenres(100, []));
        StubAi("Reason.", "Space Opera");

        Assert.Empty(await _strategy.ExamineAsync(12, CancellationToken.None));
    }

    [Fact]
    public async Task Examine_sameGenresAsNow_proposesNothing_afterOneCall()
    {
        StubBook(false, new WorkGenres(100, [HighFantasy]));
        StubAi("Fine as it is.", "High (Epic) Fantasy");

        Assert.Empty(await _strategy.ExamineAsync(12, CancellationToken.None));
        await _ai.ReceivedWithAnyArgs(1).SuggestBookGenresAsync(default!, default);
    }

    [Fact]
    public async Task Examine_dropsAnAncestor_evenWhenTheAiKeepsIt()
    {
        StubBook(false, new WorkGenres(100, [Fantasy, HighFantasy]));
        StubAi("Same genres.", "Fantasy", "High (Epic) Fantasy");

        var proposal = Assert.Single(await _strategy.ExamineAsync(12, CancellationToken.None));

        Assert.Equal("Fantasy, High (Epic) Fantasy", proposal.CurrentValue);
        Assert.Equal("High (Epic) Fantasy", proposal.ProposedValue);
        Assert.Equal("""{"works":[{"workId":100,"genreIds":[2]}]}""", proposal.Payload);
        Assert.Equal("Removes Fantasy: High (Epic) Fantasy is one of its sub-genres, so Fantasy is implied.", proposal.Reason);
    }

    [Fact]
    public async Task Examine_aiNamesNothing_stillFixesAnAncestorInTheOtherWorks()
    {
        StubBook(false, new WorkGenres(100, [Fantasy]), new WorkGenres(101, [Fantasy, HighFantasy]));
        StubAi("Nothing to add.");

        var proposal = Assert.Single(await _strategy.ExamineAsync(12, CancellationToken.None));

        Assert.Equal("""{"works":[{"workId":101,"genreIds":[2]}]}""", proposal.Payload);
    }

    [Fact]
    public async Task Examine_payload_isTheSameWhateverOrderTheAiAnswersIn()
    {
        StubBook(false, new WorkGenres(100, []));
        StubAi("One.", "Grimdark", "Poetry");
        var first = Assert.Single(await _strategy.ExamineAsync(12, CancellationToken.None));
        StubAi("Two, differently worded.", "Poetry", "Grimdark");
        var second = Assert.Single(await new BookGenresTidyStrategy(_dispatcher, _ai).ExamineAsync(12, CancellationToken.None));

        Assert.Equal(first.Payload, second.Payload);
        Assert.Equal("""{"works":[{"workId":100,"genreIds":[3,6]}]}""", first.Payload);
    }

    [Fact]
    public async Task Examine_bookGone_orWithNoWorks_makesNoAiCall()
    {
        Assert.Empty(await _strategy.ExamineAsync(99, CancellationToken.None));
        StubBook(false);
        Assert.Empty(await _strategy.ExamineAsync(12, CancellationToken.None));

        await _ai.DidNotReceiveWithAnyArgs().SuggestBookGenresAsync(default!, default);
    }

    [Fact]
    public async Task Examine_flaggedBook_isMoreConfidentThanASampledOne()
    {
        StubBook(false, new WorkGenres(100, []));
        StubAi("R.", "Grimdark");
        var flagged = Assert.Single(await _strategy.ExamineAsync(12, CancellationToken.None));
        StubBook(false, new WorkGenres(100, [Fantasy]));
        var sampled = Assert.Single(await _strategy.ExamineAsync(12, CancellationToken.None));

        Assert.True(flagged.Confidence > sampled.Confidence);
    }

    [Fact]
    public void AddTidyStrategy_registersTheScopedStrategy_andTheKindWithoutBuildingIt()
    {
        var services = new ServiceCollection();
        services.AddSingleton(_dispatcher);
        services.AddTidyStrategy<BookGenresTidyStrategy>(TidyProposalKind.BookGenres);
        using var provider = services.BuildServiceProvider(validateScopes: true);

        // IAIAssistantService is not registered: reading the kinds must not need it.
        var registration = Assert.Single(provider.GetServices<TidyStrategyRegistration>());
        Assert.Equal(TidyProposalKind.BookGenres, registration.Kind);
        Assert.Contains(services, d => d.ServiceType == typeof(ITidyStrategy)
            && d.ImplementationType == typeof(BookGenresTidyStrategy) && d.Lifetime == ServiceLifetime.Scoped);
    }
}
