using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Genres;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Api;

// POST /api/lookups/photo and /photo/rank behind a TestServer with the real
// antiforgery middleware in the pipeline, the AI provider and the lookups stubbed.
[Trait("Category", TestCategories.Unit)]
public class PhotoLookupEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IBookLookupService _lookup = Substitute.For<IBookLookupService>();
    private readonly IAIAssistantService _ai = Substitute.For<IAIAssistantService>();
    private AIProviderFactory _factory = null!;

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0];

    private static PhotoField<T> Sure<T>(T value) => new(value, 0.9);

    private static BookPhotoReading Reading(
        string? isbn = null, bool reference = false, string? kind = null, double titleConfidence = 0.9) =>
        new(Title: new PhotoField<string>("Mort", titleConfidence),
            Subtitle: Sure("A Discworld Novel"),
            Contributors:
            [
                new PhotoContributor("Terry Pratchett", AuthorRole.Author, 0.9),
                new PhotoContributor("Paul Kidby", AuthorRole.Illustrator, 0.8),
                new PhotoContributor("Somebody Else", AuthorRole.Editor, 0.2),
            ],
            Publisher: Sure("Gollancz"),
            Year: null,
            EditionNumber: null,
            Isbn: isbn is null ? null : Sure(isbn),
            ReferenceWork: new ReferenceWorkHint(reference, kind, 0.9));

    private static BookSearchCandidate Candidate(string key, int year) =>
        new(key, "Mort", "Terry Pratchett", year, 1, null, null,
            EarliestEditionYear: year, LatestEditionYear: year);

    private static readonly BookLookupResult Hit = new(
        Isbn: "9780575041851", Title: "Mort", Subtitle: null, Author: "Terry Pratchett",
        Publisher: "Gollancz", GenreCandidates: [], DatePrinted: null, CoverUrl: null, Source: "Open Library");

    private async Task<WebApplication> StartAsync(bool providerConfigured = true, BookPhotoReading? reading = null)
    {
        var options = providerConfigured
            ? new AIOptions
            {
                DefaultProvider = AIProvider.Anthropic,
                AzureOpenAI = new AzureOpenAIOptions { Endpoint = "https://example.invalid/", ApiKey = "key", Deployment = "gpt" },
            }
            : new AIOptions();
        _factory = Substitute.For<AIProviderFactory>(_dispatcher, Options.Create(options), NullLoggerFactory.Instance);
        _factory.Initialize();
        _factory.GetService().Returns(_ai);
        _ai.ReadBookFromImagesAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(reading);
        _dispatcher.Query(Arg.Any<FindEditionByIsbn>(), Arg.Any<CancellationToken>()).Returns((ExistingBookMatch?)null);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddAntiforgery();
        builder.Services.AddSingleton(_dispatcher);
        builder.Services.AddSingleton(_lookup);
        builder.Services.AddSingleton(Substitute.For<SeriesMatchService>(_dispatcher));
        builder.Services.AddSingleton(_factory);
        builder.Services.AddSingleton(new BookPhotoMatcher(_lookup, _dispatcher, _factory,NullLogger<BookPhotoMatcher>.Instance));
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        app.UseAntiforgery();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    private static HttpRequestMessage PhotoRequest(
        int count = 1, string contentType = "image/jpeg", int bytes = 4, bool withHeader = true, byte[]? payload = null)
    {
        var form = new MultipartFormDataContent { { new StringContent("x"), "other" } };
        for (var i = 0; i < count; i++)
        {
            var file = new ByteArrayContent(payload ?? (bytes == Jpeg.Length ? Jpeg : new byte[bytes]));
            file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
            form.Add(file, "photos", $"photo{i}.jpg");
        }

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/lookups/photo") { Content = form };
        if (withHeader) request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement> ReadValidationErrorsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await ReadAsync(response)).GetProperty("errors").GetProperty("photos");
    }

    [Fact]
    public async Task CrossSitePhoto_is403_andTheFormIsNeverRead()
    {
        await using var app = await StartAsync();
        var request = PhotoRequest();
        request.Headers.Add("Sec-Fetch-Site", "cross-site");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().ReadBookFromImagesAsync(default!, default);
    }

    [Fact]
    public async Task NoProvider_is503_beforeAnythingIsRead()
    {
        await using var app = await StartAsync(providerConfigured: false);

        var response = await app.GetTestClient().SendAsync(PhotoRequest());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Photo reading is not available", (await ReadAsync(response)).GetProperty("title").GetString());
        await _ai.DidNotReceiveWithAnyArgs().ReadBookFromImagesAsync(default!, default);
    }

    [Fact]
    public async Task NoFiles_is400OnPhotos()
    {
        await using var app = await StartAsync(reading: Reading());

        var response = await app.GetTestClient().SendAsync(PhotoRequest(count: 0));

        Assert.Equal(1, (await ReadValidationErrorsAsync(response)).GetArrayLength());
    }

    [Fact]
    public async Task FiveFiles_is400OnPhotos()
    {
        await using var app = await StartAsync(reading: Reading());

        var response = await app.GetTestClient().SendAsync(PhotoRequest(count: 5));

        Assert.Equal(1, (await ReadValidationErrorsAsync(response)).GetArrayLength());
        await _ai.DidNotReceiveWithAnyArgs().ReadBookFromImagesAsync(default!, default);
    }

    [Fact]
    public async Task NonJpeg_is400OnPhotos()
    {
        await using var app = await StartAsync(reading: Reading());

        var response = await app.GetTestClient().SendAsync(PhotoRequest(contentType: "image/png"));

        Assert.Equal("Photos must be JPEG images.", (await ReadValidationErrorsAsync(response))[0].GetString());
    }

    [Fact]
    public async Task JpegContentTypeWithoutJpegMagicBytes_is400_andNoAiCall()
    {
        await using var app = await StartAsync(reading: Reading());

        var response = await app.GetTestClient().SendAsync(
            PhotoRequest(payload: [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A]));

        Assert.Equal("Photos must be JPEG images.", (await ReadValidationErrorsAsync(response))[0].GetString());
        await _ai.DidNotReceiveWithAnyArgs().ReadBookFromImagesAsync(default!, default);
    }

    [Fact]
    public async Task OversizePhoto_is400OnPhotos()
    {
        await using var app = await StartAsync(reading: Reading());

        var response = await app.GetTestClient().SendAsync(
            PhotoRequest(bytes: (int)LookupEndpoints.MaxPhotoBytes + 1));

        Assert.Equal("Each photo must be at most 4 MiB.", (await ReadValidationErrorsAsync(response))[0].GetString());
    }

    [Fact]
    public async Task WithoutXRequestedWith_is403FromTheGroupFilter()
    {
        await using var app = await StartAsync(reading: Reading());

        var response = await app.GetTestClient().SendAsync(PhotoRequest(withHeader: false));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().ReadBookFromImagesAsync(default!, default);
    }

    [Fact]
    public async Task UnreadablePhoto_is422Problem()
    {
        await using var app = await StartAsync(reading: null);

        var response = await app.GetTestClient().SendAsync(PhotoRequest());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(
            "Couldn't read a book from that photo. Try another one, or fill the form in by hand.",
            (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task ProviderFailure_is422Problem()
    {
        await using var app = await StartAsync(reading: Reading());
        _ai.ReadBookFromImagesAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));

        var response = await app.GetTestClient().SendAsync(PhotoRequest());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task PhotoBytes_reachTheProviderAsBase64()
    {
        await using var app = await StartAsync(reading: Reading());

        await app.GetTestClient().SendAsync(PhotoRequest());

        await _ai.Received(1).ReadBookFromImagesAsync(
            Arg.Is<IReadOnlyList<string>>(l => l.Count == 1 && l[0] == Convert.ToBase64String(Jpeg)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OwnedIsbn_returnsExisting_andSkipsTheProvider()
    {
        var owned = new ExistingBookMatch(1, 2, "Mort", "Terry Pratchett", 1,
            null, null, null, null, null, DatePrecision.Day, BookFormat.MassMarketPaperback);
        await using var app = await StartAsync(reading: Reading(isbn: "9780575041851"));
        _dispatcher.Query(Arg.Is<FindEditionByIsbn>(q => q.Isbn == "9780575041851"), Arg.Any<CancellationToken>())
            .Returns(owned);

        var response = await app.GetTestClient().SendAsync(PhotoRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(2, body.GetProperty("existing").GetProperty("editionId").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("isbnMatch").ValueKind);
        Assert.Equal(0, body.GetProperty("candidates").GetArrayLength());
        await _lookup.DidNotReceiveWithAnyArgs().LookupByIsbnAsync(default!, default);
        await _lookup.DidNotReceiveWithAnyArgs().SearchEditionsAsync(default, default, default, default);
    }

    [Fact]
    public async Task IsbnProviderMatch_returnsTheGenresItsSubjectsFit()
    {
        await using var app = await StartAsync(reading: Reading(isbn: "9780575041851"));
        _lookup.LookupByIsbnAsync("9780575041851", Arg.Any<CancellationToken>())
            .Returns(Hit with { GenreCandidates = ["Fantasy fiction"] });
        _dispatcher.Query(Arg.Is<MatchGenres>(q => q.Candidates.SequenceEqual(new[] { "Fantasy fiction" })), Arg.Any<CancellationToken>())
            .Returns(new[] { 4, 1 });

        var body = await ReadAsync(await app.GetTestClient().SendAsync(PhotoRequest()));

        Assert.Equal([4, 1], body.GetProperty("isbnMatchGenreIds").EnumerateArray().Select(i => i.GetInt32()));
        Assert.Equal(0, body.GetProperty("referenceGenreIds").GetArrayLength());
    }

    [Fact]
    public async Task ReferenceWork_returnsTheGenresItsHintFits()
    {
        await using var app = await StartAsync(reading: Reading(reference: true, kind: "dictionary"));
        _dispatcher.Query(Arg.Is<MatchGenres>(q => q.Candidates.SequenceEqual(new[] { "Dictionaries" })), Arg.Any<CancellationToken>())
            .Returns(new[] { 9, 8 });

        var body = await ReadAsync(await app.GetTestClient().SendAsync(PhotoRequest()));

        Assert.Equal([9, 8], body.GetProperty("referenceGenreIds").EnumerateArray().Select(i => i.GetInt32()));
        Assert.Equal(0, body.GetProperty("isbnMatchGenreIds").GetArrayLength());
    }

    [Fact]
    public async Task IsbnProviderMatch_returnsIsbnMatch_withoutSearching()
    {
        await using var app = await StartAsync(reading: Reading(isbn: "9780575041851"));
        _lookup.LookupByIsbnAsync("9780575041851", Arg.Any<CancellationToken>()).Returns(Hit);

        var response = await app.GetTestClient().SendAsync(PhotoRequest());

        var body = await ReadAsync(response);
        Assert.Equal("Mort", body.GetProperty("isbnMatch").GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("existing").ValueKind);
        Assert.False(body.GetProperty("asksYear").GetBoolean());
        Assert.False(body.GetProperty("asksFormat").GetBoolean());
        await _lookup.DidNotReceiveWithAnyArgs().SearchEditionsAsync(default, default, default, default);
    }

    [Fact]
    public async Task TitleAndAuthor_returnRankedCandidates_hints_andAsksForTheYear()
    {
        await using var app = await StartAsync(reading: Reading());
        _lookup.SearchEditionsAsync("Mort", "Terry Pratchett", Arg.Any<BookCandidateHints?>(), Arg.Any<CancellationToken>())
            .Returns(new EditionSearchResult([Candidate("/works/OL1W", 1987)], [BookSearchCandidate.OpenLibrarySource], []));

        var response = await app.GetTestClient().SendAsync(PhotoRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("/works/OL1W", body.GetProperty("candidates")[0].GetProperty("workKey").GetString());
        var hints = body.GetProperty("hints");
        Assert.Equal("Mort", hints.GetProperty("title").GetString());
        Assert.Equal("Terry Pratchett", hints.GetProperty("author").GetString());
        Assert.Equal("Gollancz", hints.GetProperty("publisher").GetString());
        Assert.Equal(JsonValueKind.Null, hints.GetProperty("year").ValueKind);
        Assert.True(body.GetProperty("asksYear").GetBoolean());
        Assert.True(body.GetProperty("asksFormat").GetBoolean());
    }

    [Fact]
    public async Task SubtitleAndCreditedNames_reachTheHints()
    {
        await using var app = await StartAsync(reading: Reading());
        _lookup.SearchEditionsAsync("Mort", "Terry Pratchett", Arg.Any<BookCandidateHints?>(), Arg.Any<CancellationToken>())
            .Returns(new EditionSearchResult([Candidate("/works/OL1W", 1987)], [BookSearchCandidate.OpenLibrarySource], []));

        await app.GetTestClient().SendAsync(PhotoRequest());

        // The low-confidence editor is left out, as every other field below MinConfidence is.
        await _lookup.Received(1).SearchEditionsAsync("Mort", "Terry Pratchett",
            Arg.Is<BookCandidateHints?>(h => h != null && h.Subtitle == "A Discworld Novel"
                && h.Contributors != null && h.Contributors.SequenceEqual(new[] { "Terry Pratchett", "Paul Kidby" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NoAuthorRead_searchesOnTheEditor()
    {
        var reading = Reading() with
        {
            Title = Sure("Tennyson"),
            Subtitle = Sure("Selected Poems"),
            Contributors =
            [
                new PhotoContributor("Somebody Unsure", AuthorRole.Editor, 0.3),
                new PhotoContributor("Michael Millgate", AuthorRole.Editor, 0.9),
            ],
            Publisher = Sure("Oxford University Press"),
            Year = Sure(1963),
        };
        await using var app = await StartAsync(reading: reading);
        _lookup.SearchEditionsAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<BookCandidateHints?>(), Arg.Any<CancellationToken>())
            .Returns(new EditionSearchResult([], [BookSearchCandidate.OpenLibrarySource], []));

        await app.GetTestClient().SendAsync(PhotoRequest());

        await _lookup.Received(1).SearchEditionsAsync("Tennyson", "Michael Millgate",
            Arg.Is<BookCandidateHints?>(h => h != null && h.Author == "Michael Millgate"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task NoCandidates_asksNothing()
    {
        await using var app = await StartAsync(reading: Reading());
        _lookup.SearchEditionsAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<BookCandidateHints?>(), Arg.Any<CancellationToken>())
            .Returns(new EditionSearchResult([], [BookSearchCandidate.OpenLibrarySource], []));

        var body = await ReadAsync(await app.GetTestClient().SendAsync(PhotoRequest()));

        Assert.False(body.GetProperty("asksYear").GetBoolean());
        Assert.False(body.GetProperty("asksFormat").GetBoolean());
    }

    [Fact]
    public async Task SomeCataloguesFailed_theyAreNamedBesideTheCandidates()
    {
        await using var app = await StartAsync(reading: Reading());
        _lookup.SearchEditionsAsync("Mort", "Terry Pratchett", Arg.Any<BookCandidateHints?>(), Arg.Any<CancellationToken>())
            .Returns(new EditionSearchResult([Candidate("/works/OL1W", 1987)], [BookSearchCandidate.OpenLibrarySource], [BookSearchCandidate.TroveSource]));

        var body = await ReadAsync(await app.GetTestClient().SendAsync(PhotoRequest()));

        Assert.Equal(1, body.GetProperty("candidates").GetArrayLength());
        Assert.Equal([BookSearchCandidate.TroveSource], body.GetProperty("failedCatalogues").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task EveryCatalogueFailed_noCandidatesAndAllNamed()
    {
        var all = new[] { BookSearchCandidate.OpenLibrarySource, BookSearchCandidate.GoogleBooksSource, BookSearchCandidate.TroveSource };
        await using var app = await StartAsync(reading: Reading());
        _lookup.SearchEditionsAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<BookCandidateHints?>(), Arg.Any<CancellationToken>())
            .Returns(new EditionSearchResult([], [], all));

        var body = await ReadAsync(await app.GetTestClient().SendAsync(PhotoRequest()));

        Assert.Equal(0, body.GetProperty("candidates").GetArrayLength());
        Assert.Equal(all, body.GetProperty("failedCatalogues").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("Mort", body.GetProperty("hints").GetProperty("title").GetString());
    }

    [Fact]
    public async Task Reading_omitsFieldsBelowTheConfidenceThreshold()
    {
        await using var app = await StartAsync(reading: Reading(titleConfidence: 0.2) with
        {
            Year = new PhotoField<int>(1987, 0.3),
            EditionNumber = Sure(2),
        });

        var body = await ReadAsync(await app.GetTestClient().SendAsync(PhotoRequest()));

        var reading = body.GetProperty("reading");
        Assert.Equal(JsonValueKind.Null, reading.GetProperty("title").ValueKind);
        Assert.Equal(JsonValueKind.Null, reading.GetProperty("year").ValueKind);
        Assert.Equal(2, reading.GetProperty("editionNumber").GetInt32());
        Assert.Equal("Gollancz", reading.GetProperty("publisher").GetString());
        Assert.Equal("A Discworld Novel", reading.GetProperty("subtitle").GetString());
        Assert.Equal(["Terry Pratchett"], reading.GetProperty("authors").EnumerateArray().Select(a => a.GetString()));
        var contributors = reading.GetProperty("contributors");
        Assert.Equal(1, contributors.GetArrayLength());
        Assert.Equal("Paul Kidby", contributors[0].GetProperty("name").GetString());
        Assert.Equal("Illustrator", contributors[0].GetProperty("role").GetString());
        Assert.DoesNotContain("confidence", reading.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Dictionary of Slang", "Dictionaries")]
    [InlineData("pocket atlas", "Atlases")]
    [InlineData(null, "Reference")]
    [InlineData("handbook", "Reference")]
    public async Task ReferenceWork_carriesTheGenreHint(string? kind, string expected)
    {
        await using var app = await StartAsync(reading: Reading(reference: true, kind: kind));

        var reading = (await ReadAsync(await app.GetTestClient().SendAsync(PhotoRequest()))).GetProperty("reading");

        Assert.True(reading.GetProperty("isReferenceWork").GetBoolean());
        Assert.Equal(expected, reading.GetProperty("genreHint").GetString());
    }

    [Fact]
    public async Task NotAReferenceWork_hasNoGenreHint()
    {
        await using var app = await StartAsync(reading: Reading());

        var reading = (await ReadAsync(await app.GetTestClient().SendAsync(PhotoRequest()))).GetProperty("reading");

        Assert.False(reading.GetProperty("isReferenceWork").GetBoolean());
        Assert.Equal(JsonValueKind.Null, reading.GetProperty("genreHint").ValueKind);
    }

    [Fact]
    public async Task ProviderNotConfiguredAsDefault_isSwitchedToAnAvailableOne()
    {
        await using var app = await StartAsync(reading: Reading());

        var response = await app.GetTestClient().SendAsync(PhotoRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(AIProvider.AzureOpenAI, _factory.ActiveProvider);
    }

    private static HttpRequestMessage RankRequest(object body, bool withHeader = true)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/lookups/photo/rank") { Content = JsonContent.Create(body) };
        if (withHeader) request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    [Fact]
    public async Task Rank_reordersByTheYearAnswer()
    {
        await using var app = await StartAsync();
        var early = Candidate("/works/OL1W", 1970);
        var match = Candidate("/works/OL2W", 1987);
        var hints = new BookCandidateHints("Mort", "Terry Pratchett", null, 1987, null);

        var response = await app.GetTestClient().SendAsync(RankRequest(new { candidates = new[] { early, match }, hints }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var ranked = (await ReadAsync(response)).EnumerateArray().Select(c => c.GetProperty("workKey").GetString());
        Assert.Equal(["/works/OL2W", "/works/OL1W"], ranked);
    }

    [Fact]
    public async Task Rank_withoutHints_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(RankRequest(new { candidates = Array.Empty<BookSearchCandidate>() }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("hints", out _));
    }

    [Fact]
    public async Task Rank_withTooManyCandidates_is400()
    {
        await using var app = await StartAsync();
        var candidates = Enumerable.Range(0, LookupEndpoints.MaxRankCandidates + 1).Select(i => Candidate($"/works/OL{i}W", 1987));
        var hints = new BookCandidateHints("Mort", null, null, null, null);

        var response = await app.GetTestClient().SendAsync(RankRequest(new { candidates, hints }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("candidates", out _));
    }

    [Fact]
    public async Task Rank_withoutXRequestedWith_is403()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(RankRequest(new { }, withHeader: false));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
