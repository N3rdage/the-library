using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Tidy;
using BookTracker.Application.Tidy.Synopsis;
using BookTracker.Data;
using BookTracker.Data.Models;
using NSubstitute;

namespace BookTracker.Tests.Application.Tidy.Synopsis;

// Unit tests for the BookSynopsisSuggest applier, its payload and its
// subject key, with the dispatcher faked.
[Trait("Category", TestCategories.Unit)]
public class BookSynopsisSuggestApplierTests
{
    private const string Text = "The first three Discworld novels in one volume.";

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly BookSynopsisSuggestApplier _applier;

    public BookSynopsisSuggestApplierTests() => _applier = new BookSynopsisSuggestApplier(_dispatcher);

    private Task ApplyAsync(string subject, string payload) =>
        _applier.ApplyAsync(new TidyProposalToApply(1, TidyProposalKind.BookSynopsisSuggest, subject, payload), CancellationToken.None);

    private static string Payload(int bookId) =>
        BookSynopsisSuggestPayload.Serialize(new BookSynopsisSuggestPayload(bookId, Text));

    [Fact]
    public void Kind_isBookSynopsisSuggest() => Assert.Equal(TidyProposalKind.BookSynopsisSuggest, _applier.Kind);

    [Fact]
    public async Task Apply_dispatchesTheSuggestCommand()
    {
        await ApplyAsync("book:5", Payload(5));

        await _dispatcher.Received(1).Send(new SuggestBookSynopsis(5, Text), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Apply_badSubjectPayloadOrMismatch_isADomainRuleError()
    {
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("work:5", Payload(5)));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("book:x", Payload(5)));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("book:5", "nonsense"));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("book:5", Payload(6)));
        await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("book:5", """{"bookId":5,"text":" ","basis":"modelKnowledge"}"""));
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default!, default);
    }

    [Fact]
    public async Task Apply_bookGainedASynopsis_theCommandsRefusalIsPassedOn()
    {
        _dispatcher.Send(Arg.Any<SuggestBookSynopsis>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new DomainRuleException(SuggestBookSynopsisHandler.Gained)));

        var ex = await Assert.ThrowsAsync<DomainRuleException>(() => ApplyAsync("book:5", Payload(5)));

        Assert.Equal(SuggestBookSynopsisHandler.Gained, ex.Message);
    }

    [Fact]
    public void Subject_isTheBook()
    {
        Assert.Equal("book:12", BookSynopsisSubject.Key(12));
        Assert.True(BookSynopsisSubject.TryParseBookId("book:12", out var id));
        Assert.Equal(12, id);
        Assert.False(BookSynopsisSubject.TryParseBookId("work:12", out _));
    }

    [Fact]
    public void Payload_isWrittenInAFixedShapeAndTrimmed() =>
        Assert.Equal("""{"bookId":3,"text":"New.","basis":"modelKnowledge"}""",
            BookSynopsisSuggestPayload.Serialize(new BookSynopsisSuggestPayload(3, " New.\n")));

    [Fact]
    public void Payload_roundTrips()
    {
        var payload = new BookSynopsisSuggestPayload(3, "A \"quoted\" synopsis.");

        Assert.Equal(payload, BookSynopsisSuggestPayload.Parse(BookSynopsisSuggestPayload.Serialize(payload)));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("""{"bookId":3,"text":"","basis":"modelKnowledge"}""")]
    [InlineData("""{"bookId":3,"basis":"modelKnowledge"}""")]
    [InlineData("""{"bookId":3,"text":"New.","basis":"catalogue"}""")]
    public void Payload_unreadable_isNull(string json) => Assert.Null(BookSynopsisSuggestPayload.Parse(json));
}
