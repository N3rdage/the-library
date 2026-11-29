using BookTracker.Application;
using BookTracker.Application.Tidy.Covers;
using BookTracker.Data.Models;
using BookTracker.Shared.Online;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.Services.Tidy.Covers;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using SkiaSharp;

namespace BookTracker.Tests.Services.Tidy.Covers;

// Unit tests for the Cover strategy with the dispatcher and the lookup faked.
[Trait("Category", TestCategories.Unit)]
public class CoverTidyStrategyTests
{
    private const string Isbn = "9780441013593";

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IBookLookupService _lookup = Substitute.For<IBookLookupService>();
    private readonly ICoverImageDownloader _downloader = Substitute.For<ICoverImageDownloader>();
    private readonly CoverTidyStrategy _strategy;

    public CoverTidyStrategyTests()
    {
        _lookup.SearchByTitleAuthorAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<BookSearchCandidate>());
        _lookup.GetWorkEditionsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<OnlineEdition>());
        _strategy = new CoverTidyStrategy(_dispatcher, _lookup, _downloader, NullLogger<CoverTidyStrategy>.Instance);
    }

    private void StubBook(params CoverEdition[] editions) =>
        _dispatcher.Query(Arg.Is<GetBookCoverEditions>(q => q.BookId == 7), Arg.Any<CancellationToken>())
            .Returns(new BookCoverEditions(7, "Dune", "Frank Herbert", null, editions));

    private static CoverEdition NoCover(string? isbn = Isbn) =>
        new(12, isbn, BookFormat.MassMarketPaperback, null, CoverTidyFlag.NoCover, 0);

    private static CoverEdition Shared(string? isbn = Isbn) =>
        new(12, isbn, BookFormat.MassMarketPaperback, "https://p.test/placeholder.jpg", CoverTidyFlag.SharedUrl, 3);

    private void StubIsbn(string? coverUrl, string? workKey = null) =>
        _lookup.LookupByIsbnAsync(Isbn, Arg.Any<CancellationToken>())
            .Returns(new BookLookupResult(Isbn, "Dune", null, null, null, [], null, coverUrl, "Open Library", WorkKey: workKey));

    [Fact]
    public void Kind_isCover() => Assert.Equal(TidyProposalKind.Cover, _strategy.Kind);

    [Fact]
    public async Task GetBookIds_isTheCandidatesQuery()
    {
        _dispatcher.Query(Arg.Any<GetCoverTidyCandidates>(), Arg.Any<CancellationToken>()).Returns(new[] { 3, 9 });

        Assert.Equal([3, 9], await _strategy.GetBookIdsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Examine_isbnCatalogueCover_isProposedAt90()
    {
        StubBook(NoCover());
        StubIsbn("https://c.test/dune.jpg");

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal((TidyProposalKind.Cover, "edition:12", 90), (proposal.Kind, proposal.SubjectKey, proposal.Confidence));
        Assert.Equal("Dune (ISBN 9780441013593)", proposal.SubjectLabel);
        Assert.Equal("No cover", proposal.CurrentValue);
        Assert.Equal("Use https://c.test/dune.jpg", proposal.ProposedValue);
        Assert.Equal("""{"editionId":12,"url":"https://c.test/dune.jpg"}""", proposal.Payload);
        Assert.Equal("No cover. The Open Library catalogue's cover for ISBN 9780441013593.", proposal.Reason);
        await _lookup.DidNotReceiveWithAnyArgs().GetWorkEditionsAsync(default!, default);
    }

    [Fact]
    public async Task Examine_catalogueReturnsTheCurrentUrl_fallsThroughToWorkEditions()
    {
        StubBook(Shared());
        StubIsbn("https://p.test/placeholder.jpg", "/works/OL1W");
        _lookup.GetWorkEditionsAsync("/works/OL1W", Arg.Any<CancellationToken>()).Returns(new[]
        {
            new OnlineEdition(null, "Dune", "Ace", "1990", null, "https://c.test/ace.jpg", null),
        });

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(60, proposal.Confidence);
        Assert.Equal("""{"editionId":12,"url":"https://c.test/ace.jpg"}""", proposal.Payload);
        Assert.Equal("The same cover URL is on 3 other book(s), likely a provider placeholder. Another edition of this work on Open Library (Ace, 1990).",
            proposal.Reason);
        Assert.Equal("https://p.test/placeholder.jpg", proposal.CurrentValue);
        await _lookup.DidNotReceiveWithAnyArgs().SearchByTitleAuthorAsync(default, default, default);
    }

    [Fact]
    public async Task Examine_workEditions_preferTheMatchingIsbn_andSkipThoseWithoutACover()
    {
        StubBook(NoCover());
        StubIsbn(null, "/works/OL1W");
        _lookup.GetWorkEditionsAsync("/works/OL1W", Arg.Any<CancellationToken>()).Returns(new[]
        {
            new OnlineEdition(null, "Dune", "A", null, null, null, null),
            new OnlineEdition("111", "Dune", "B", null, null, "https://c.test/b.jpg", null),
            new OnlineEdition(Isbn, "Dune", null, null, null, "https://c.test/own.jpg", null),
        });

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal("""{"editionId":12,"url":"https://c.test/own.jpg"}""", proposal.Payload);
        Assert.Equal("No cover. Another edition of this work on Open Library.", proposal.Reason);
    }

    [Fact]
    public async Task Examine_noIsbn_searchesByTitle_thenReadsWorkEditions()
    {
        StubBook(NoCover(null));
        _lookup.SearchByTitleAuthorAsync("Dune", "Frank Herbert", Arg.Any<CancellationToken>()).Returns(new[]
        {
            new BookSearchCandidate("/works/OL9W", "Dune Messiah", null, null, null, null, null),
            new BookSearchCandidate("/works/OL1W", "Dune!", null, null, null, null, null),
        });
        _lookup.GetWorkEditionsAsync("/works/OL1W", Arg.Any<CancellationToken>()).Returns(new[]
        {
            new OnlineEdition(null, "Dune", "Ace", null, null, "https://c.test/ace.jpg", null),
        });

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(60, proposal.Confidence);
        Assert.Equal("Dune (MassMarketPaperback)", proposal.SubjectLabel);
        await _lookup.DidNotReceiveWithAnyArgs().LookupByIsbnAsync(default!, default);
    }

    [Fact]
    public async Task Examine_titleSearchWithNoMatchingTitle_needsAPhoto()
    {
        StubBook(NoCover(null));
        _lookup.SearchByTitleAuthorAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(new[]
        {
            new BookSearchCandidate("/works/OL9W", "Dune Messiah", null, null, null, null, null),
        });

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal("""{"editionId":12,"url":null}""", proposal.Payload);
        await _lookup.DidNotReceiveWithAnyArgs().GetWorkEditionsAsync(default!, default);
    }

    [Theory]
    [InlineData(CoverTidyFlag.NoCover, 100)]
    [InlineData(CoverTidyFlag.SharedUrl, 80)]
    public async Task Examine_nothingFound_needsAPhoto(CoverTidyFlag flag, int confidence)
    {
        StubBook(flag == CoverTidyFlag.NoCover ? NoCover() : Shared());
        StubIsbn(null);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(confidence, proposal.Confidence);
        Assert.StartsWith("Needs a photo:", proposal.ProposedValue);
        Assert.Equal("""{"editionId":12,"url":null}""", proposal.Payload);
    }

    private const string CoverUrl = "https://c.test/current.png";

    private static CoverEdition Unflagged() =>
        new(12, Isbn, BookFormat.MassMarketPaperback, CoverUrl, null, 0);

    private static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Teal);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private void StubDownload(byte[]? bytes) =>
        _downloader.DownloadAsync(CoverUrl, Arg.Any<CancellationToken>())
            .Returns(bytes is null ? null : new DownloadedCover(bytes, "image/png"));

    [Fact]
    public async Task Examine_tooSmallCover_isFlaggedWithItsSize_andReplaced()
    {
        StubBook(Unflagged());
        StubDownload(Png(100, 149));
        StubIsbn("https://c.test/dune.jpg");

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(90, proposal.Confidence);
        Assert.Equal("The cover is 100x149 px, too small for a book. The Open Library catalogue's cover for ISBN 9780441013593.",
            proposal.Reason);
        Assert.Equal(CoverUrl, proposal.CurrentValue);
    }

    [Fact]
    public async Task Examine_wrongShapeCover_nothingFound_needsAPhotoAt70()
    {
        StubBook(Unflagged());
        StubDownload(Png(600, 400));
        StubIsbn(null);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(70, proposal.Confidence);
        Assert.Equal("The cover is 600x400 px, the wrong shape for a book.", proposal.Reason);
        Assert.Equal("""{"editionId":12,"url":null}""", proposal.Payload);
    }

    [Fact]
    public async Task Examine_tooNarrowCover_isWrongShape()
    {
        StubBook(Unflagged());
        StubDownload(Png(200, 1000));
        StubIsbn(null);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal("The cover is 200x1000 px, the wrong shape for a book.", proposal.Reason);
    }

    [Fact]
    public async Task Examine_goodCover_givesNoProposalAndNoLookups()
    {
        StubBook(Unflagged());
        StubDownload(Png(600, 900));

        Assert.Empty(await _strategy.ExamineAsync(7, CancellationToken.None));

        await _lookup.DidNotReceiveWithAnyArgs().LookupByIsbnAsync(default!, default);
    }

    [Fact]
    public async Task Examine_failedDownload_givesNoProposalAndDoesNotThrow()
    {
        StubBook(Unflagged());
        StubDownload(null);

        Assert.Empty(await _strategy.ExamineAsync(7, CancellationToken.None));
    }

    [Fact]
    public async Task Examine_undecodableDownload_givesNoProposal()
    {
        StubBook(Unflagged());
        StubDownload([1, 2, 3]);

        Assert.Empty(await _strategy.ExamineAsync(7, CancellationToken.None));
    }

    [Fact]
    public async Task Examine_flaggedEditions_areNotDownloaded()
    {
        StubBook(NoCover());
        StubIsbn("https://c.test/dune.jpg");

        await _strategy.ExamineAsync(7, CancellationToken.None);

        await _downloader.DidNotReceiveWithAnyArgs().DownloadAsync(default!, default);
    }

    [Fact]
    public async Task Examine_isbnFoundButWorkKeyBlank_fallsBackToTitleSearch()
    {
        StubBook(NoCover());
        StubIsbn(null, "  ");
        _lookup.SearchByTitleAuthorAsync("Dune", "Frank Herbert", Arg.Any<CancellationToken>()).Returns(new[]
        {
            new BookSearchCandidate("/works/OL1W", "Dune", null, null, null, null, null),
        });
        _lookup.GetWorkEditionsAsync("/works/OL1W", Arg.Any<CancellationToken>()).Returns(new[]
        {
            new OnlineEdition(null, "Dune", "Ace", null, null, "https://c.test/ace.jpg", null),
        });

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(60, proposal.Confidence);
        Assert.Equal("""{"editionId":12,"url":"https://c.test/ace.jpg"}""", proposal.Payload);
    }

    [Fact]
    public async Task Examine_isDeterministic()
    {
        StubBook(NoCover());
        StubIsbn("https://c.test/dune.jpg");

        var first = await _strategy.ExamineAsync(7, CancellationToken.None);
        var second = await _strategy.ExamineAsync(7, CancellationToken.None);

        Assert.Equal(first.Select(p => p.Payload), second.Select(p => p.Payload));
    }

    [Fact]
    public async Task Examine_longReason_isCutToTheLimit()
    {
        StubBook(NoCover());
        StubIsbn("https://c.test/dune.jpg");
        _lookup.LookupByIsbnAsync(Isbn, Arg.Any<CancellationToken>()).Returns(
            new BookLookupResult(Isbn, "Dune", null, null, null, [], null, "https://c.test/dune.jpg", new string('x', 900)));

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(TidyProposal.ReasonMaxLength, proposal.Reason.Length);
        Assert.EndsWith("…", proposal.Reason);
    }

    [Fact]
    public async Task Examine_bookGone_noProposalsAndNoLookups()
    {
        Assert.Empty(await _strategy.ExamineAsync(99, CancellationToken.None));

        await _lookup.DidNotReceiveWithAnyArgs().LookupByIsbnAsync(default!, default);
        await _lookup.DidNotReceiveWithAnyArgs().SearchByTitleAuthorAsync(default, default, default);
        await _lookup.DidNotReceiveWithAnyArgs().GetWorkEditionsAsync(default!, default);
    }
}
