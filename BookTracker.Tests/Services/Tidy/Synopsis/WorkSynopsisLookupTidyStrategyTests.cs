using BookTracker.Application;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy.Synopsis;
using NSubstitute;

namespace BookTracker.Tests.Services.Tidy.Synopsis;

// Unit tests for the WorkSynopsisLookup strategy with the dispatcher and the
// lookup faked. No AI service is involved.
[Trait("Category", TestCategories.Unit)]
public class WorkSynopsisLookupTidyStrategyTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IBookLookupService _lookup = Substitute.For<IBookLookupService>();
    private readonly WorkSynopsisLookupTidyStrategy _strategy;

    public WorkSynopsisLookupTidyStrategyTests() =>
        _strategy = new WorkSynopsisLookupTidyStrategy(_dispatcher, _lookup);

    private void StubBook(string[] isbns, bool hasSynopsis = false, int works = 1)
    {
        var list = Enumerable.Range(0, works)
            .Select(i => new BookSynopsisLookupWork(20 + i, "Mort", i == 0 && hasSynopsis)).ToList();
        _dispatcher.Query(Arg.Is<GetBookSynopsisLookup>(q => q.BookId == 7), Arg.Any<CancellationToken>())
            .Returns(new BookSynopsisLookup(7, "Mort", list, isbns));
    }

    private void StubIsbn(string isbn, string? description, SynopsisSource source = SynopsisSource.OpenLibrary) =>
        _lookup.LookupByIsbnAsync(isbn, Arg.Any<CancellationToken>())
            .Returns(new BookLookupResult(isbn, "Mort", null, null, null, [], null, null, "Open Library",
                Description: description, DescriptionSource: source));

    [Fact]
    public void Kind_isWorkSynopsisLookup() =>
        Assert.Equal(TidyProposalKind.WorkSynopsisLookup, _strategy.Kind);

    [Fact]
    public async Task GetBookIds_isTheCandidatesQuery()
    {
        _dispatcher.Query(Arg.Any<GetSynopsisLookupCandidates>(), Arg.Any<CancellationToken>()).Returns(new[] { 3, 9 });

        Assert.Equal([3, 9], await _strategy.GetBookIdsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Examine_firstIsbnWithADescriptionWins()
    {
        StubBook(["111", "222", "333"]);
        StubIsbn("111", "  ");
        StubIsbn("222", "Death takes an apprentice.", SynopsisSource.GoogleBooks);
        StubIsbn("333", "Another.");

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(TidyProposalKind.WorkSynopsisLookup, proposal.Kind);
        Assert.Equal("work:20", proposal.SubjectKey);
        Assert.Equal("Mort", proposal.SubjectLabel);
        Assert.Equal("Death takes an apprentice.", proposal.ProposedValue);
        Assert.Equal("""{"workId":20,"text":"Death takes an apprentice.","source":"GoogleBooks"}""", proposal.Payload);
        Assert.Equal("From Google Books, looked up by ISBN 222.", proposal.Reason);
        Assert.Equal(WorkSynopsisLookupTidyStrategy.Confidence, proposal.Confidence);
        await _lookup.DidNotReceive().LookupByIsbnAsync("333", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_looksUpAtMostThreeIsbns()
    {
        StubBook(["1", "2", "3", "4"]);
        StubIsbn("4", "Late.");

        Assert.Empty(await _strategy.ExamineAsync(7, CancellationToken.None));
        await _lookup.DidNotReceive().LookupByIsbnAsync("4", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_noDescription_isNone()
    {
        StubBook(["111", "222"]);
        StubIsbn("111", null);

        Assert.Empty(await _strategy.ExamineAsync(7, CancellationToken.None));
    }

    [Fact]
    public async Task Examine_workGainedASynopsis_isNoneWithoutALookup()
    {
        StubBook(["111"], hasSynopsis: true);

        Assert.Empty(await _strategy.ExamineAsync(7, CancellationToken.None));
        await _lookup.DidNotReceiveWithAnyArgs().LookupByIsbnAsync(default!, default);
    }

    [Fact]
    public async Task Examine_moreThanOneWork_orGoneBook_isNone()
    {
        StubBook(["111"], works: 2);

        Assert.Empty(await _strategy.ExamineAsync(7, CancellationToken.None));
        Assert.Empty(await _strategy.ExamineAsync(8, CancellationToken.None));
    }

    [Fact]
    public async Task Examine_longText_isCutForTheValue_butKeptInFullInThePayload()
    {
        StubBook(["111"]);
        var text = new string('a', 3000);
        StubIsbn("111", text);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(TidyProposal.ValueMaxLength, proposal.ProposedValue.Length);
        Assert.EndsWith("…", proposal.ProposedValue);
        Assert.Equal(text, SynopsisLookupPayload.Parse(proposal.Payload)!.Text);
    }

    [Fact]
    public async Task Examine_textOverTheSynopsisLimit_isCutToIt()
    {
        StubBook(["111"]);
        StubIsbn("111", new string('a', SynopsisRules.MaxLength + 50));

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(SynopsisRules.MaxLength, SynopsisLookupPayload.Parse(proposal.Payload)!.Text.Length);
    }
}
