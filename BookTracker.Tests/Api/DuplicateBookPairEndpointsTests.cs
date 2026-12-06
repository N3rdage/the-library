using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Duplicates;
using BookTracker.Web;
using BookTracker.Web.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Api;

// The book-pair outcome and resolve endpoints behind a TestServer, with the dispatcher stubbed.
[Trait("Category", TestCategories.Unit)]
public class DuplicateBookPairEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(_dispatcher);

        var app = builder.Build();
        app.CreateApiGroup().MapDuplicateBookPairEndpoints();
        await app.StartAsync();
        return app;
    }

    private static Task<HttpResponseMessage> PostAsync(WebApplication app, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/duplicates/books/resolve") { Content = JsonContent.Create(body) };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return app.GetTestClient().SendAsync(request);
    }

    [Fact]
    public async Task Outcomes_return_the_descriptions_for_each_survivor_and_outcome()
    {
        _dispatcher.Query(Arg.Any<GetBookPairOutcomes>(), Arg.Any<CancellationToken>())
            .Returns(new BookPairOutcomes([
                new BookPairOutcomeDescription(3, BookPairOutcome.CapturedTwice, "Deletes the other."),
                new BookPairOutcomeDescription(5, BookPairOutcome.NotSameBook, "Marks the pair.")]));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/duplicates/books/outcomes?idA=3&idB=5");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(Arg.Is<GetBookPairOutcomes>(q => q.IdA == 3 && q.IdB == 5), Arg.Any<CancellationToken>());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var first = json.GetProperty("descriptions")[0];
        Assert.Equal(3, first.GetProperty("survivorId").GetInt32());
        Assert.Equal("CapturedTwice", first.GetProperty("outcome").GetString());
        Assert.Equal("Deletes the other.", first.GetProperty("description").GetString());
    }

    [Theory]
    [InlineData(0, 2, "idA")]
    [InlineData(1, -2, "idB")]
    [InlineData(3, 3, "idB")]
    public async Task Outcomes_refuse_ids_that_cannot_name_a_pair(int idA, int idB, string field)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync($"/api/duplicates/books/outcomes?idA={idA}&idB={idB}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty(field, out _));
        await _dispatcher.DidNotReceiveWithAnyArgs().Query(default(GetBookPairOutcomes)!, default);
    }

    [Fact]
    public async Task Outcomes_for_a_book_that_is_gone_are_not_found()
    {
        _dispatcher.Query(Arg.Any<GetBookPairOutcomes>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Books 1 and 2 were not both found."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/duplicates/books/outcomes?idA=1&idB=2");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Resolve_dispatches_the_command_and_returns_the_result()
    {
        _dispatcher.Send(Arg.Any<ResolveBookPair>(), Arg.Any<CancellationToken>())
            .Returns(new BookPairResolution(true, null, "Deleted the duplicate.", true));
        await using var app = await StartAsync();

        var response = await PostAsync(app, new { idA = 1, idB = 2, outcome = "CapturedTwice", survivorId = 2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Send(
            new ResolveBookPair(1, 2, BookPairOutcome.CapturedTwice, 2), Arg.Any<CancellationToken>());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal("Deleted the duplicate.", json.GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_refused_step_is_a_conflict_problem_with_the_message()
    {
        _dispatcher.Send(Arg.Any<ResolveBookPair>(), Arg.Any<CancellationToken>())
            .Returns(new BookPairResolution(false, "A copy is lent out.", null, false));
        await using var app = await StartAsync();

        var response = await PostAsync(app, new { idA = 1, idB = 2, outcome = "CapturedTwice", survivorId = 1 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("A copy is lent out.", json.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Resolving_a_book_that_is_gone_is_not_found()
    {
        _dispatcher.Send(Arg.Any<ResolveBookPair>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Books 1 and 2 were not both found."));
        await using var app = await StartAsync();

        var response = await PostAsync(app, new { idA = 1, idB = 2, outcome = "NotSameBook", survivorId = 1 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("outcome")]
    [InlineData("survivorId")]
    [InlineData("idA")]
    [InlineData("idB")]
    public async Task Resolve_refuses_a_body_missing_a_required_field_and_dispatches_nothing(string missing)
    {
        await using var app = await StartAsync();
        var body = new Dictionary<string, object>
        {
            ["idA"] = 1,
            ["idB"] = 2,
            ["outcome"] = "CapturedTwice",
            ["survivorId"] = 1,
        };
        body.Remove(missing);

        var response = await PostAsync(app, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(ResolveBookPair)!, default);
    }

    [Theory]
    [InlineData(0, 2, "CapturedTwice", 2, "idA")]
    [InlineData(4, 4, "CapturedTwice", 4, "idB")]
    [InlineData(1, 2, "CapturedTwice", 3, "survivorId")]
    [InlineData(1, 2, "Merge", 1, "outcome")]
    [InlineData(1, 2, "99", 1, "outcome")]
    public async Task Resolve_refuses_a_request_that_cannot_name_a_pair_outcome_and_survivor(
        int idA, int idB, string outcome, int survivorId, string field)
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, new { idA, idB, outcome, survivorId });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(json.GetProperty("errors").EnumerateObject(), p => p.Name.Equals(field, StringComparison.OrdinalIgnoreCase));
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(ResolveBookPair)!, default);
    }
}
