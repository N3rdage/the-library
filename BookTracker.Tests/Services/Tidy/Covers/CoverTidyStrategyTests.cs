using System.Security.Cryptography;
using BookTracker.Application;
using BookTracker.Application.Tidy.Covers;
using BookTracker.Data.Models;
using BookTracker.Shared.Online;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Covers;
using BookTracker.Web.Services.Tidy.Covers;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using SkiaSharp;

namespace BookTracker.Tests.Services.Tidy.Covers;

// Unit tests for the Cover strategy with the dispatcher, the lookup and the
// download faked.
[Trait("Category", TestCategories.Unit)]
public class CoverTidyStrategyTests
{
    private const string Isbn = "9780441013593";

    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IBookLookupService _lookup = Substitute.For<IBookLookupService>();
    private readonly ICoverImageDownloader _downloader = Substitute.For<ICoverImageDownloader>();
    private readonly IAIAssistantService _ai = Substitute.For<IAIAssistantService>();
    private readonly CoverTidyStrategy _strategy;

    public CoverTidyStrategyTests()
    {
        _lookup.SearchByTitleAuthorAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>(), Arg.Any<BookCandidateHints?>())
            .Returns(Array.Empty<BookSearchCandidate>());
        _lookup.GetWorkEditionsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<OnlineEdition>());
        _strategy = new CoverTidyStrategy(_dispatcher, _lookup, _downloader, _ai, NullLogger<CoverTidyStrategy>.Instance);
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
        await _dispatcher.Received(1).Send(Arg.Any<SweepCoverImageHashes>(), Arg.Any<CancellationToken>());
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
        await _lookup.DidNotReceiveWithAnyArgs().SearchByTitleAuthorAsync(default, default, default, default);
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
        _lookup.SearchByTitleAuthorAsync("Dune", "Frank Herbert", Arg.Any<CancellationToken>(), Arg.Any<BookCandidateHints?>()).Returns(new[]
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
        _lookup.SearchByTitleAuthorAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<CancellationToken>(), Arg.Any<BookCandidateHints?>()).Returns(new[]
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

    private void StubDownload(byte[]? bytes, string url = CoverUrl) =>
        _downloader.DownloadAsync(url, Arg.Any<CancellationToken>())
            .Returns(bytes is null ? null : new DownloadedCover(bytes, "image/png"));

    private void StubSameImageBooks(int count) =>
        _dispatcher.Query(Arg.Any<GetSameCoverImageBookCount>(), Arg.Any<CancellationToken>()).Returns(count);

    [Fact]
    public async Task Examine_downloadedCover_recordsItsHashWithTheEditionAndUrl()
    {
        var bytes = Png(600, 900);
        StubBook(Unflagged());
        StubDownload(bytes);
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes));

        await _strategy.ExamineAsync(7, CancellationToken.None);

        await _dispatcher.Received(1).Send(new RecordCoverImageHash(12, CoverUrl, sha256), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Query(new GetSameCoverImageBookCount(7, sha256), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_sameImageAsOtherBooks_isFlagged_beforeTheSizeCheck_andNeedsAPhotoAt80()
    {
        StubBook(Unflagged());
        StubDownload(Png(100, 149));
        StubSameImageBooks(4);
        StubIsbn(null);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(80, proposal.Confidence);
        Assert.Equal("The same image is on 4 other book(s), likely a provider placeholder.", proposal.Reason);
        Assert.Equal("""{"editionId":12,"url":null}""", proposal.Payload);
    }

    [Fact]
    public async Task Examine_sameImage_catalogueCoverThatIsTheSameImage_isPassedOver()
    {
        var placeholder = Png(600, 900);
        StubBook(Unflagged());
        StubDownload(placeholder);
        StubSameImageBooks(2);
        StubIsbn("https://c.test/dune.jpg", "/works/OL1W");
        StubDownload(placeholder, "https://c.test/dune.jpg");
        _lookup.GetWorkEditionsAsync("/works/OL1W", Arg.Any<CancellationToken>()).Returns(new[]
        {
            new OnlineEdition(null, "Dune", "Ace", null, null, "https://c.test/ace.jpg", null),
        });
        StubDownload(Png(400, 600), "https://c.test/ace.jpg");

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(60, proposal.Confidence);
        Assert.Equal("""{"editionId":12,"url":"https://c.test/ace.jpg"}""", proposal.Payload);
    }

    [Fact]
    public async Task Examine_imageFlag_unsuitableOrUndownloadableCandidates_arePassedOver()
    {
        StubBook(Unflagged());
        StubDownload(Png(600, 400));
        StubIsbn("https://c.test/tiny.jpg", "/works/OL1W");
        StubDownload(Png(90, 120), "https://c.test/tiny.jpg");
        _lookup.GetWorkEditionsAsync("/works/OL1W", Arg.Any<CancellationToken>()).Returns(new[]
        {
            new OnlineEdition(Isbn, "Dune", null, null, null, "https://c.test/missing.jpg", null),
            new OnlineEdition(null, "Dune", "Ace", null, null, "https://c.test/ace.jpg", null),
        });
        StubDownload(Png(400, 600), "https://c.test/ace.jpg");

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal("""{"editionId":12,"url":"https://c.test/ace.jpg"}""", proposal.Payload);
    }

    [Fact]
    public async Task Examine_imageFlag_downloadsAtMostTheCapOfWorkEditions()
    {
        StubBook(Unflagged());
        StubDownload(Png(600, 400));
        StubIsbn(null, "/works/OL1W");
        var editions = Enumerable.Range(1, CoverTidyStrategy.MaxCandidateDownloads + 3)
            .Select(i => new OnlineEdition(null, "Dune", null, null, null, $"https://c.test/{i}.jpg", null))
            .ToArray();
        _lookup.GetWorkEditionsAsync("/works/OL1W", Arg.Any<CancellationToken>()).Returns(editions);
        StubDownload(Png(400, 600), $"https://c.test/{CoverTidyStrategy.MaxCandidateDownloads + 1}.jpg");

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal("""{"editionId":12,"url":null}""", proposal.Payload);
        await _downloader.Received(1 + CoverTidyStrategy.MaxCandidateDownloads)
            .DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_databaseFlag_candidateIsNotDownloaded()
    {
        StubBook(Shared());
        StubIsbn("https://c.test/dune.jpg");

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(90, proposal.Confidence);
        await _downloader.DidNotReceiveWithAnyArgs().DownloadAsync(default!, default);
    }

    [Fact]
    public async Task Examine_tooSmallCover_isFlaggedWithItsSize_andReplaced()
    {
        StubBook(Unflagged());
        StubDownload(Png(100, 149));
        StubIsbn("https://c.test/dune.jpg");
        StubDownload(Png(400, 600), "https://c.test/dune.jpg");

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
        _lookup.SearchByTitleAuthorAsync("Dune", "Frank Herbert", Arg.Any<CancellationToken>(), Arg.Any<BookCandidateHints?>()).Returns(new[]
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

    // A small cover of a book with no replacement anywhere: needs a photo at 70
    // before any AI answer.
    private void StubTooSmallCover()
    {
        StubBook(Unflagged());
        StubDownload(Png(100, 149));
        StubSameImageBooks(0);
        StubIsbn(null);
    }

    private void StubCheck(bool isThisBook, int confidence, string reason = "The title is different.") =>
        _ai.CheckCoverImageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new CoverCheckResult(isThisBook, confidence, reason));

    [Fact]
    public async Task Examine_aiSaysNotThisBook_raisesConfidenceAndAddsTheReason()
    {
        StubTooSmallCover();
        StubCheck(false, 90);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(85, proposal.Confidence);
        Assert.Equal("The cover is 100x149 px, too small for a book. AI check: not a cover of this book (The title is different.).",
            proposal.Reason);
        await _ai.Received(1).CheckCoverImageAsync(
            Arg.Is<string>(b => b.Length > 0), "Dune", "Frank Herbert", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Examine_aiSaysNotThisBook_capsConfidenceAt100()
    {
        StubBook(Unflagged());
        StubDownload(Png(100, 149));
        StubSameImageBooks(0);
        StubIsbn("https://c.test/dune.jpg");
        StubDownload(Png(400, 600), "https://c.test/dune.jpg");
        StubCheck(false, 90);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(100, proposal.Confidence);
        Assert.Contains("https://c.test/dune.jpg", proposal.Payload);
    }

    [Fact]
    public async Task Examine_aiSaysRealCover_lowersConfidenceAndSaysSo()
    {
        StubTooSmallCover();
        StubCheck(true, 80, "It shows the Dune title.");

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(40, proposal.Confidence);
        Assert.EndsWith("AI check: looks like a real cover of this book (It shows the Dune title.).", proposal.Reason);
    }

    [Fact]
    public async Task Examine_aiSaysRealCover_appliesToAReplacementProposalToo()
    {
        StubBook(Unflagged());
        StubDownload(Png(100, 149));
        StubSameImageBooks(0);
        StubIsbn("https://c.test/dune.jpg");
        StubDownload(Png(400, 600), "https://c.test/dune.jpg");
        StubCheck(true, 100);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(60, proposal.Confidence);
        Assert.Contains("https://c.test/dune.jpg", proposal.Payload);
    }

    [Fact]
    public async Task Examine_aiAnswersNull_leavesTheProposalAsItWas()
    {
        StubTooSmallCover();
        _ai.CheckCoverImageAsync(default!, default!, default!, default).ReturnsForAnyArgs((CoverCheckResult?)null);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(70, proposal.Confidence);
        Assert.Equal("The cover is 100x149 px, too small for a book.", proposal.Reason);
        await _ai.ReceivedWithAnyArgs(1).CheckCoverImageAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Examine_aiThrows_leavesTheProposalAsItWas()
    {
        StubTooSmallCover();
        _ai.CheckCoverImageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("boom"));

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(70, proposal.Confidence);
    }

    [Fact]
    public async Task Examine_aiCallTimesOut_leavesTheProposalAsItWas()
    {
        StubTooSmallCover();
        _ai.CheckCoverImageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new TaskCanceledException("timeout"));

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(70, proposal.Confidence);
        Assert.DoesNotContain("AI check", proposal.Reason);
    }

    [Fact]
    public async Task Examine_runCancelledDuringAiCall_propagates()
    {
        using var cts = new CancellationTokenSource();
        StubTooSmallCover();
        _ai.CheckCoverImageAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<CoverCheckResult?>(_ => { cts.Cancel(); throw new OperationCanceledException(cts.Token); });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _strategy.ExamineAsync(7, cts.Token));
    }

    [Fact]
    public async Task Examine_firstDoubtfulCoverCannotBeConverted_laterEditionsAreNotAsked()
    {
        StubBook(
            new CoverEdition(12, null, BookFormat.MassMarketPaperback, "https://c.test/a.png", null, 0),
            new CoverEdition(13, null, BookFormat.Hardcover, "https://c.test/b.png", null, 0));
        _downloader.DownloadAsync("https://c.test/a.png", Arg.Any<CancellationToken>()).Returns(new DownloadedCover([1, 2, 3], "image/png"));
        StubDownload(Png(100, 149), "https://c.test/b.png");
        StubSameImageBooks(2);
        StubIsbn(null);
        StubCheck(false, 90);

        var proposals = await _strategy.ExamineAsync(7, CancellationToken.None);

        Assert.Equal(2, proposals.Count);
        await _ai.DidNotReceiveWithAnyArgs().CheckCoverImageAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Examine_aiAnswerBelowMinimumConfidence_isIgnored()
    {
        StubTooSmallCover();
        StubCheck(false, CoverTidyStrategy.MinCheckConfidence - 1);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(70, proposal.Confidence);
        Assert.DoesNotContain("AI check", proposal.Reason);
    }

    [Fact]
    public async Task Examine_noCoverAndSharedUrl_neverCallTheAi()
    {
        StubBook(NoCover(), Shared() with { EditionId = 13 });
        StubIsbn(null);
        StubCheck(false, 100);

        var proposals = await _strategy.ExamineAsync(7, CancellationToken.None);

        Assert.Equal(2, proposals.Count);
        await _ai.DidNotReceiveWithAnyArgs().CheckCoverImageAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Examine_twoDoubtfulEditions_askTheAiOnceAboutTheFirst()
    {
        StubBook(
            new CoverEdition(12, null, BookFormat.MassMarketPaperback, "https://c.test/a.png", null, 0),
            new CoverEdition(13, null, BookFormat.Hardcover, "https://c.test/b.png", null, 0));
        StubDownload(Png(100, 149), "https://c.test/a.png");
        StubDownload(Png(90, 120), "https://c.test/b.png");
        StubSameImageBooks(0);
        StubCheck(false, 90);

        var proposals = await _strategy.ExamineAsync(7, CancellationToken.None);

        Assert.Equal([85, 70], proposals.Select(p => p.Confidence));
        await _ai.ReceivedWithAnyArgs(1).CheckCoverImageAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Examine_coverThatCannotBeConverted_skipsTheCall()
    {
        StubBook(Unflagged());
        _downloader.DownloadAsync(CoverUrl, Arg.Any<CancellationToken>()).Returns(new DownloadedCover([1, 2, 3], "image/png"));
        StubSameImageBooks(2);
        StubIsbn(null);
        StubCheck(false, 90);

        var proposal = Assert.Single(await _strategy.ExamineAsync(7, CancellationToken.None));

        Assert.Equal(80, proposal.Confidence);
        await _ai.DidNotReceiveWithAnyArgs().CheckCoverImageAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task Examine_bookGone_noProposalsAndNoLookups()
    {
        Assert.Empty(await _strategy.ExamineAsync(99, CancellationToken.None));

        await _lookup.DidNotReceiveWithAnyArgs().LookupByIsbnAsync(default!, default);
        await _lookup.DidNotReceiveWithAnyArgs().SearchByTitleAuthorAsync(default, default, default, default);
        await _lookup.DidNotReceiveWithAnyArgs().GetWorkEditionsAsync(default!, default);
    }
}
