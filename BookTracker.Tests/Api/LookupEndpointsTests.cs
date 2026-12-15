using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Genres;
using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The lookups group, and the problem-details mapping of the api group, behind
// a TestServer so the status codes and content types are the real ones.
[Trait("Category", TestCategories.Unit)]
public class LookupEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IBookLookupService _lookup = Substitute.For<IBookLookupService>();
    private readonly SeriesMatchService _seriesMatch;

    public LookupEndpointsTests()
    {
        _seriesMatch = Substitute.For<SeriesMatchService>(_dispatcher);
    }

    private static readonly BookLookupResult Hit = new(
        Isbn: "9780552124751",
        Title: "The Colour of Magic",
        Subtitle: null,
        Author: "Terry Pratchett",
        Publisher: "Corgi",
        GenreCandidates: [],
        DatePrinted: null,
        CoverUrl: null,
        Source: "Open Library");

    private static readonly SeriesMatch Suggestion = new(
        7, "Discworld", SeriesType.Series, MatchReason.AuthorMatch, "This author has an existing series");

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(_dispatcher);
        builder.Services.AddSingleton(_lookup);
        builder.Services.AddSingleton(_seriesMatch);
        builder.Services.AddSingleton(Substitute.For<AIProviderFactory>(_dispatcher, Options.Create(new AIOptions()), NullLoggerFactory.Instance));
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        var api = app.MapApi();
        api.MapGet("/throw-domain", () => { throw new DomainRuleException("Rating must be 0 to 5."); });
        api.MapGet("/throw-missing", () => { throw new NotFoundException("Book 9 does not exist."); });
        api.MapGet("/throw-other", () => { throw new InvalidOperationException("secret"); });
        await app.StartAsync();
        return app;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task OwnedIsbn_returnsExisting_andSkipsTheProvider()
    {
        var owned = new ExistingBookMatch(1, 2, "The Colour of Magic", "Terry Pratchett", 1,
            null, null, null, null, null, DatePrecision.Day, BookFormat.MassMarketPaperback);
        _dispatcher.Query(Arg.Is<FindEditionByIsbn>(q => q.Isbn == "9780552124751"), Arg.Any<CancellationToken>())
            .Returns(owned);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/isbn/978-0-552-12475-1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(2, body.GetProperty("existing").GetProperty("editionId").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("match").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("seriesSuggestion").ValueKind);
        await _lookup.DidNotReceiveWithAnyArgs().LookupByIsbnAsync(default!, default);
    }

    [Fact]
    public async Task UnownedIsbn_returnsMatchAndSeriesSuggestion()
    {
        _lookup.LookupByIsbnAsync("9780552124751", Arg.Any<CancellationToken>()).Returns(Hit);
        _seriesMatch.FindMatchAsync(Hit).Returns(Suggestion);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("existing").ValueKind);
        Assert.Equal("The Colour of Magic", body.GetProperty("match").GetProperty("title").GetString());
        Assert.Equal("Discworld", body.GetProperty("seriesSuggestion").GetProperty("seriesName").GetString());
    }

    [Fact]
    public async Task UnownedIsbn_returnsTheGenresTheSubjectsFit()
    {
        var withSubjects = Hit with { GenreCandidates = ["Fantasy fiction"] };
        _lookup.LookupByIsbnAsync("9780552124751", Arg.Any<CancellationToken>()).Returns(withSubjects);
        _dispatcher.Query(Arg.Is<MatchGenres>(q => q.Candidates.SequenceEqual(new[] { "Fantasy fiction" })), Arg.Any<CancellationToken>())
            .Returns(new[] { 4, 1 });
        await using var app = await StartAsync();

        var body = await ReadAsync(await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751"));

        Assert.Equal([4, 1], body.GetProperty("matchedGenreIds").EnumerateArray().Select(i => i.GetInt32()));
    }

    [Fact]
    public async Task UnownedIsbn_returnsEachSubjectWithItsGenres()
    {
        var withSubjects = Hit with { GenreCandidates = ["Fantasy fiction", "Cookery"] };
        _lookup.LookupByIsbnAsync("9780552124751", Arg.Any<CancellationToken>()).Returns(withSubjects);
        _dispatcher.Query(Arg.Is<MatchSubjectGenres>(q => q.Subjects.SequenceEqual(new[] { "Fantasy fiction", "Cookery" })), Arg.Any<CancellationToken>())
            .Returns(new[] { new SubjectGenres("Fantasy fiction", [4, 1]), new SubjectGenres("Cookery", []) });
        await using var app = await StartAsync();

        var body = await ReadAsync(await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751"));

        var rows = body.GetProperty("subjectGenres").EnumerateArray().ToList();
        Assert.Equal("Fantasy fiction", rows[0].GetProperty("subject").GetString());
        Assert.Equal([4, 1], rows[0].GetProperty("genreIds").EnumerateArray().Select(i => i.GetInt32()));
        Assert.Equal(0, rows[1].GetProperty("genreIds").GetArrayLength());
    }

    [Fact]
    public async Task OwnedIsbn_hasNoMatchedGenres()
    {
        var owned = new ExistingBookMatch(1, 2, "The Colour of Magic", "Terry Pratchett", 1,
            null, null, null, null, null, DatePrecision.Day, BookFormat.MassMarketPaperback);
        _dispatcher.Query(Arg.Any<FindEditionByIsbn>(), Arg.Any<CancellationToken>()).Returns(owned);
        await using var app = await StartAsync();

        var body = await ReadAsync(await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751"));

        Assert.Equal(0, body.GetProperty("matchedGenreIds").GetArrayLength());
    }

    [Fact]
    public async Task ProviderMiss_is404Problem()
    {
        _lookup.LookupByIsbnAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((BookLookupResult?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/isbn/9780552124751");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("No match found for ISBN 9780552124751.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task MalformedIsbn_is400ValidationProblemOnIsbn()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/isbn/12345");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("isbn", out _));
        await _lookup.DidNotReceiveWithAnyArgs().LookupByIsbnAsync(default!, default);
    }

    [Fact]
    public async Task SearchWithNothingToSearchFor_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/search?title=%20&author=");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("title", out _));
    }

    [Fact]
    public async Task Search_trimsAndReturnsTheCandidates()
    {
        var candidate = new BookSearchCandidate("/works/OL1W", "Mort", "Terry Pratchett", 1987, 12, null, null);
        _lookup.SearchEditionsAsync("Mort", null, null, Arg.Any<CancellationToken>())
            .Returns(new EditionSearchResult([candidate], [BookSearchCandidate.OpenLibrarySource], []));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/search?title=%20Mort%20");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("/works/OL1W", body.GetProperty("candidates")[0].GetProperty("workKey").GetString());
        Assert.Equal(0, body.GetProperty("failedCatalogues").GetArrayLength());
    }

    [Fact]
    public async Task Search_namesTheCataloguesThatDidNotAnswer()
    {
        _lookup.SearchEditionsAsync("Mort", null, null, Arg.Any<CancellationToken>())
            .Returns(new EditionSearchResult([], [BookSearchCandidate.TroveSource], [BookSearchCandidate.OpenLibrarySource, BookSearchCandidate.GoogleBooksSource]));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/search?title=Mort");

        var body = await ReadAsync(response);
        Assert.Equal(0, body.GetProperty("candidates").GetArrayLength());
        Assert.Equal(
            [BookSearchCandidate.OpenLibrarySource, BookSearchCandidate.GoogleBooksSource],
            body.GetProperty("failedCatalogues").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task SeriesSuggestion_found_isReturned()
    {
        _seriesMatch.FindMatchAsync("Mort", "Terry Pratchett").Returns(Suggestion);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/series-suggestion?title=Mort&author=Terry%20Pratchett");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Discworld", body.GetProperty("seriesName").GetString());
        Assert.Equal("AuthorMatch", body.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task SeriesSuggestion_none_is204()
    {
        _seriesMatch.FindMatchAsync("Mort", "Nobody").Returns((SeriesMatch?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/lookups/series-suggestion?title=Mort&author=Nobody");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task DomainRuleException_is409WithItsMessage()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/throw-domain");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("Rating must be 0 to 5.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task NotFoundException_is404Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/throw-missing");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Book 9 does not exist.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task OtherException_staysAnUnhandledError()
    {
        await using var app = await StartAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => app.GetTestClient().GetAsync("/api/throw-other"));
    }
}
