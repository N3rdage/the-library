using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Ai;
using BookTracker.Application.Books;
using BookTracker.Application.Series;
using BookTracker.Application.Works;
using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Api;

// The AI assistant page's genre cleanup and collection helper endpoints behind a
// TestServer, with the dispatcher and the AI provider stubbed.
[Trait("Category", TestCategories.Unit)]
public class AiGenreCollectionEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly IAIAssistantService _ai = Substitute.For<IAIAssistantService>();
    private AIProviderFactory _factory = null!;

    private async Task<WebApplication> StartAsync(bool providerConfigured = true)
    {
        var options = providerConfigured
            ? new AIOptions
            {
                DefaultProvider = AIProvider.Anthropic,
                Anthropic = new AnthropicOptions { ApiKey = "key" },
            }
            : new AIOptions();
        _factory = Substitute.For<AIProviderFactory>(_dispatcher, Options.Create(options), NullLoggerFactory.Instance);
        _factory.Initialize();
        _factory.GetService().Returns(_ai);

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddAntiforgery();
        builder.Services.AddSingleton(_dispatcher);
        builder.Services.AddSingleton(Substitute.For<IBookLookupService>());
        builder.Services.AddSingleton(Substitute.For<SeriesMatchService>(_dispatcher));
        builder.Services.AddSingleton(_factory);
        builder.Services.AddSingleton(new BookPhotoMatcher(Substitute.For<IBookLookupService>(), _dispatcher, _factory, NullLogger<BookPhotoMatcher>.Instance));
        builder.Services.AddSingleton(Options.Create(options));
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        app.UseAntiforgery();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    private static Task<HttpResponseMessage> PostAsync(WebApplication app, string url, object? body = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(body ?? new { }),
        };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return app.GetTestClient().SendAsync(request);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static readonly BookGenreRow Mort = new(7, "Mort", "A Discworld Novel", "Terry Pratchett", ["Fantasy"]);

    private void ReturnsRows(params BookGenreRow[] rows) =>
        _dispatcher.Query(Arg.Any<GetBooksNeedingGenres>(), Arg.Any<CancellationToken>()).Returns(rows.ToList());

    [Fact]
    public async Task GenreCleanup_listsTheBooks()
    {
        await using var app = await StartAsync();
        ReturnsRows(Mort);

        var response = await app.GetTestClient().GetAsync("/api/ai/genre-cleanup");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var book = (await ReadAsync(response)).GetProperty("books")[0];
        Assert.Equal(7, book.GetProperty("id").GetInt32());
        Assert.Equal("Mort", book.GetProperty("title").GetString());
        Assert.Equal("A Discworld Novel", book.GetProperty("subtitle").GetString());
        Assert.Equal("Terry Pratchett", book.GetProperty("author").GetString());
        Assert.Equal("Fantasy", book.GetProperty("currentGenres")[0].GetString());
    }

    [Fact]
    public async Task GenreSuggestion_unknownBook_is404()
    {
        await using var app = await StartAsync();
        ReturnsRows(Mort);

        var response = await PostAsync(app, "/api/ai/genre-cleanup/99/suggestion");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().SuggestGenresAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task GenreSuggestion_noProvider_is503()
    {
        await using var app = await StartAsync(providerConfigured: false);
        ReturnsRows(Mort);

        var response = await PostAsync(app, "/api/ai/genre-cleanup/7/suggestion");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().SuggestGenresAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task GenreSuggestion_unavailableProvider_is400()
    {
        await using var app = await StartAsync();
        ReturnsRows(Mort);

        var response = await PostAsync(app, "/api/ai/genre-cleanup/7/suggestion?provider=MicrosoftFoundry");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("provider", out _));
        await _ai.DidNotReceiveWithAnyArgs().SuggestGenresAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task GenreSuggestion_returnsTheSuggestion_forTheBooksRow()
    {
        await using var app = await StartAsync();
        ReturnsRows(Mort);
        _ai.SuggestGenresAsync("Mort", "Terry Pratchett", "A Discworld Novel",
                Arg.Is<IReadOnlyList<string>>(g => g.SequenceEqual(new[] { "Fantasy" })), Arg.Any<CancellationToken>())
            .Returns(new GenreSuggestionResult(["Comic Fantasy"], "Funny."));

        var response = await PostAsync(app, "/api/ai/genre-cleanup/7/suggestion?provider=Anthropic");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Comic Fantasy", body.GetProperty("suggestedGenres")[0].GetString());
        Assert.Equal("Funny.", body.GetProperty("reasoning").GetString());
    }

    [Fact]
    public async Task GenreSuggestion_aiFailure_is502WithTheMessage()
    {
        await using var app = await StartAsync();
        ReturnsRows(Mort);
        _ai.SuggestGenresAsync(default!, default!, default, default!, default)
            .ThrowsForAnyArgs(new InvalidOperationException("boom"));

        var response = await PostAsync(app, "/api/ai/genre-cleanup/7/suggestion");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("The AI provider could not answer; try again.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task AddGenres_dispatchesTheTrimmedDistinctNames_andReturnsTheBooksGenres()
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<AddGenresToWork>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<string>?)["Fantasy", "Comic Fantasy"]);

        var response = await PostAsync(app, "/api/ai/genre-cleanup/7/genres",
            new { genres = new[] { " Comic Fantasy ", "Comic Fantasy", " " } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var genres = (await ReadAsync(response)).GetProperty("genres");
        Assert.Equal("Fantasy", genres[0].GetString());
        Assert.Equal("Comic Fantasy", genres[1].GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddGenresToWork>(c => c.BookId == 7 && c.GenreNames.SequenceEqual(new[] { "Comic Fantasy" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddGenres_unknownBook_is404()
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<AddGenresToWork>(), Arg.Any<CancellationToken>())
            .Returns((IReadOnlyList<string>?)null);

        var response = await PostAsync(app, "/api/ai/genre-cleanup/7/genres", new { genres = new[] { "Fantasy" } });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(AiEndpoints.MaxGenreNames + 1, 5)]
    [InlineData(1, Genre.NameMaxLength + 1)]
    public async Task AddGenres_invalidList_is400(int count, int length)
    {
        await using var app = await StartAsync();
        var genres = Enumerable.Range(0, count).Select(i => i.ToString().PadRight(length, 'g')).ToArray();

        var response = await PostAsync(app, "/api/ai/genre-cleanup/7/genres", new { genres });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("genres", out _));
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(AddGenresToWork)!, default);
    }

    [Fact]
    public async Task AddGenres_missingList_is400()
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/ai/genre-cleanup/7/genres");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(AddGenresToWork)!, default);
    }

    [Fact]
    public async Task Collections_noProvider_is503()
    {
        await using var app = await StartAsync(providerConfigured: false);

        var response = await PostAsync(app, "/api/ai/collection-suggestions");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().SuggestCollectionsAsync(default);
    }

    [Fact]
    public async Task Collections_unavailableProvider_is400()
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/ai/collection-suggestions?provider=MicrosoftFoundry");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().SuggestCollectionsAsync(default);
    }

    [Fact]
    public async Task Collections_returnsTheGroupings()
    {
        await using var app = await StartAsync();
        _ai.SuggestCollectionsAsync(Arg.Any<CancellationToken>()).Returns(new CollectionSuggestionResult(
            [new CollectionGrouping("Discworld", "Series", "Same setting", ["Mort", "Guards! Guards!"])],
            "One grouping."));

        var response = await PostAsync(app, "/api/ai/collection-suggestions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("One grouping.", body.GetProperty("summary").GetString());
        var grouping = body.GetProperty("groupings")[0];
        Assert.Equal("Discworld", grouping.GetProperty("suggestedName").GetString());
        Assert.Equal("Series", grouping.GetProperty("type").GetString());
        Assert.Equal("Same setting", grouping.GetProperty("reasoning").GetString());
        Assert.Equal("Mort", grouping.GetProperty("bookTitles")[0].GetString());
    }

    [Fact]
    public async Task Collections_aiFailure_is502WithTheMessage()
    {
        await using var app = await StartAsync();
        _ai.SuggestCollectionsAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));

        var response = await PostAsync(app, "/api/ai/collection-suggestions");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("The AI provider could not answer; try again.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData("Series", SeriesType.Series)]
    [InlineData("series", SeriesType.Series)]
    [InlineData("Collection", SeriesType.Collection)]
    [InlineData("anything", SeriesType.Collection)]
    public async Task CreateSeries_dispatchesTheGrouping(string type, SeriesType expected)
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<CreateSeriesFromSuggestion>(), Arg.Any<CancellationToken>()).Returns((int?)12);

        var response = await PostAsync(app, "/api/ai/collection-suggestions/series",
            new { name = "  Discworld ", type, reasoning = "Same setting", bookTitles = new[] { "Mort" } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(12, (await ReadAsync(response)).GetProperty("id").GetInt32());
        await _dispatcher.Received(1).Send(
            Arg.Is<CreateSeriesFromSuggestion>(c => c.Name == "Discworld" && c.Type == expected
                && c.Description == "Same setting" && c.BookTitles.SequenceEqual(new[] { "Mort" })),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateSeries_blankName_is400(string name)
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/ai/collection-suggestions/series",
            new { name, type = "Series", reasoning = "r", bookTitles = new[] { "Mort" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("name", out _));
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(CreateSeriesFromSuggestion)!, default);
    }

    [Fact]
    public async Task CreateSeries_clashingName_is400WithTheMessage()
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<CreateSeriesFromSuggestion>(), Arg.Any<CancellationToken>()).Returns((int?)null);

        var response = await PostAsync(app, "/api/ai/collection-suggestions/series",
            new { name = "Discworld", type = "Series", reasoning = "r", bookTitles = new[] { "Mort" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var message = (await ReadAsync(response)).GetProperty("errors").GetProperty("name")[0].GetString();
        Assert.Contains("Discworld", message);
        Assert.Contains("already exists", message);
    }

    [Fact]
    public async Task CreateSeries_ruleFailureFromTheCommand_is400WithItsMessage()
    {
        await using var app = await StartAsync();
        _dispatcher.Send(Arg.Any<CreateSeriesFromSuggestion>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("A series named “Discworld” already exists."));

        var response = await PostAsync(app, "/api/ai/collection-suggestions/series",
            new { name = "Discworld", type = "Series", reasoning = "r", bookTitles = new[] { "Mort" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("A series named “Discworld” already exists.",
            (await ReadAsync(response)).GetProperty("errors").GetProperty("name")[0].GetString());
    }

    [Theory]
    [InlineData(301, 1, 1, "name")]
    [InlineData(1, AiEndpoints.MaxReasoningLength + 1, 1, "reasoning")]
    [InlineData(1, 1, AiEndpoints.MaxBookTitles + 1, "bookTitles")]
    public async Task CreateSeries_overLongInput_is400(int nameLength, int reasoningLength, int titleCount, string field)
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/ai/collection-suggestions/series", new
        {
            name = new string('n', nameLength),
            type = "Series",
            reasoning = new string('r', reasoningLength),
            bookTitles = Enumerable.Repeat("Mort", titleCount).ToArray(),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty(field, out _));
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(CreateSeriesFromSuggestion)!, default);
    }
}
