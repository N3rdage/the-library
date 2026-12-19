using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Ai;
using BookTracker.Application.Books;
using BookTracker.Application.Wishlist;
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

// The AI assistant page's endpoints (usage, advice, shopping suggestions, add to
// wishlist) behind a TestServer, with the dispatcher and the AI provider stubbed.
[Trait("Category", TestCategories.Unit)]
public class AiAssistantEndpointsTests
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

    private static readonly BookAdvisorResult Advice = new(
        "Worth a look", 7, "A solid fit.", ["Funny"], ["Long"], ["Mort"]);

    private static readonly ShoppingSuggestionResult Shopping = new(
        [new BookRecommendation("Guards! Guards!", "Terry Pratchett", "Next in the series", "Discworld")],
        "Fill the gaps.");

    [Fact]
    public async Task Usage_returnsThisMonthsLines()
    {
        await using var app = await StartAsync();
        var lines = new[] { new AiUsageLine("Anthropic", "claude-sonnet", 3, 1200, 340, 0.05m), new AiUsageLine("AzureOpenAI", "gpt-4o", 1, 10, 5, null) };
        _dispatcher.Query(Arg.Any<GetAiUsageSummary>(), Arg.Any<CancellationToken>())
            .Returns(new AiUsageSummary(lines, []));

        var response = await app.GetTestClient().GetAsync("/api/ai/usage");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var returned = (await ReadAsync(response)).GetProperty("lines");
        Assert.Equal(2, returned.GetArrayLength());
        Assert.Equal("Anthropic", returned[0].GetProperty("provider").GetString());
        Assert.Equal(3, returned[0].GetProperty("calls").GetInt32());
        Assert.Equal(1200, returned[0].GetProperty("inputTokens").GetInt64());
        Assert.Equal(JsonValueKind.Null, returned[1].GetProperty("costUsd").ValueKind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Advice_blankQuery_is400(string query)
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/ai/advice", new { query });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("query", out _));
        await _ai.DidNotReceiveWithAnyArgs().AssessBookAsync(default!, default);
    }

    [Fact]
    public async Task Advice_tooLongQuery_is400()
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/ai/advice", new { query = new string('x', AiEndpoints.MaxAdviceQueryLength + 1) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().AssessBookAsync(default!, default);
    }

    [Fact]
    public async Task Advice_noProvider_is503()
    {
        await using var app = await StartAsync(providerConfigured: false);

        var response = await PostAsync(app, "/api/ai/advice", new { query = "Mort" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().AssessBookAsync(default!, default);
    }

    [Fact]
    public async Task Advice_unavailableProvider_is400()
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/ai/advice?provider=MicrosoftFoundry", new { query = "Mort" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("provider", out _));
        await _ai.DidNotReceiveWithAnyArgs().AssessBookAsync(default!, default);
    }

    [Fact]
    public async Task Advice_returnsTheAssessment_forTheTrimmedQuery()
    {
        await using var app = await StartAsync();
        _ai.AssessBookAsync("Mort", Arg.Any<CancellationToken>()).Returns(Advice);

        var response = await PostAsync(app, "/api/ai/advice?provider=Anthropic", new { query = "  Mort  " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Worth a look", body.GetProperty("verdict").GetString());
        Assert.Equal(7, body.GetProperty("suitabilityScore").GetInt32());
        Assert.Equal("A solid fit.", body.GetProperty("analysis").GetString());
        Assert.Equal("Funny", body.GetProperty("pros")[0].GetString());
        Assert.Equal("Long", body.GetProperty("cons")[0].GetString());
        Assert.Equal("Mort", body.GetProperty("similarInLibrary")[0].GetString());
    }

    [Fact]
    public async Task Advice_aiFailure_is502WithAFixedDetail()
    {
        await using var app = await StartAsync();
        _ai.AssessBookAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("rate limited"));

        var response = await PostAsync(app, "/api/ai/advice", new { query = "Mort" });

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("The AI provider could not answer; try again.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Advice_aiFailure_doesNotLeakTheProviderText()
    {
        await using var app = await StartAsync();
        _ai.AssessBookAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("401 invalid key sk-ant-api03-SECRET"));

        var response = await PostAsync(app, "/api/ai/advice", new { query = "Mort" });

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.DoesNotContain("sk-ant-api03-SECRET", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Shopping_noProvider_is503()
    {
        await using var app = await StartAsync(providerConfigured: false);

        var response = await PostAsync(app, "/api/ai/shopping-suggestions");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().SuggestShoppingListAsync(default);
    }

    [Fact]
    public async Task Shopping_unavailableProvider_is400()
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/ai/shopping-suggestions?provider=MicrosoftFoundry");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _ai.DidNotReceiveWithAnyArgs().SuggestShoppingListAsync(default);
    }

    [Fact]
    public async Task Shopping_returnsTheSuggestions()
    {
        await using var app = await StartAsync();
        _ai.SuggestShoppingListAsync(Arg.Any<CancellationToken>()).Returns(Shopping);

        var response = await PostAsync(app, "/api/ai/shopping-suggestions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Fill the gaps.", body.GetProperty("summary").GetString());
        var rec = body.GetProperty("recommendations")[0];
        Assert.Equal("Guards! Guards!", rec.GetProperty("title").GetString());
        Assert.Equal("Terry Pratchett", rec.GetProperty("author").GetString());
        Assert.Equal("Next in the series", rec.GetProperty("reasoning").GetString());
        Assert.Equal("Discworld", rec.GetProperty("seriesContext").GetString());
    }

    [Fact]
    public async Task Shopping_aiFailure_is502WithTheMessage()
    {
        await using var app = await StartAsync();
        _ai.SuggestShoppingListAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));

        var response = await PostAsync(app, "/api/ai/shopping-suggestions");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Equal("The AI provider could not answer; try again.", (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Wishlist_newRecommendation_isAdded()
    {
        await using var app = await StartAsync();
        _dispatcher.Query(Arg.Any<GetWishlistItemExists>(), Arg.Any<CancellationToken>()).Returns(false);

        var response = await PostAsync(app, "/api/ai/shopping-suggestions/wishlist",
            new { title = "Guards! Guards!", author = "Terry Pratchett" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("added").GetBoolean());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddWishlistItem>(c => c.Title == "Guards! Guards!" && c.Author == "Terry Pratchett"
                && c.Priority == WishlistPriority.Medium && c.CoverUrl == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Wishlist_duplicateRecommendation_isNotAddedAgain()
    {
        await using var app = await StartAsync();
        _dispatcher.Query(Arg.Any<GetWishlistItemExists>(), Arg.Any<CancellationToken>()).Returns(true);

        var response = await PostAsync(app, "/api/ai/shopping-suggestions/wishlist",
            new { title = "Guards! Guards!", author = "Terry Pratchett" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await ReadAsync(response)).GetProperty("added").GetBoolean());
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(AddWishlistItem)!, default);
    }

    [Fact]
    public async Task Wishlist_blankTitle_is400()
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/ai/shopping-suggestions/wishlist", new { title = " ", author = "A" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty("title", out _));
    }

    [Theory]
    [InlineData(301, 1, "title")]
    [InlineData(1, 201, "author")]
    public async Task Wishlist_overLongField_is400(int titleLength, int authorLength, string field)
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/ai/shopping-suggestions/wishlist",
            new { title = new string('t', titleLength), author = new string('a', authorLength) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadAsync(response)).GetProperty("errors").TryGetProperty(field, out _));
    }
}
