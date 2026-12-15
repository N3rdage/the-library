using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Tidy;
using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Api;

// The Tidy-up page's endpoints behind a TestServer, with the dispatcher stubbed.
[Trait("Category", TestCategories.Unit)]
public class TidyEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();
    private readonly AIOptions _ai = new();

    private async Task<WebApplication> StartAsync(params TidyProposalKind[] strategyKinds)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(_dispatcher);
        builder.Services.AddSingleton(new TidyRunPricing(Options.Create(_ai)));
        foreach (var kind in strategyKinds)
            builder.Services.AddSingleton(new TidyStrategyRegistration(kind));

        var app = builder.Build();
        app.CreateApiGroup().MapTidyEndpoints();
        await app.StartAsync();
        return app;
    }

    private static Task<HttpResponseMessage> SendAsync(WebApplication app, HttpMethod method, string url, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return app.GetTestClient().SendAsync(request);
    }

    private static async Task AssertInvalidAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty(field, out _));
    }

    private static TidyRunRow Run(int id) => new(
        id, TidyProposalKind.Cover, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), null,
        1.00m, 50, 12, 0.0042m, TidyRunState.Running, null, 1200, 300, ["gpt-4o-mini"]);

    private static TidyProposalRow Proposal(int id) => new(
        id, 3, TidyProposalKind.BookGenres, "book:1", "Dune", "SF", "Science fiction", "Broader", 80,
        TidyProposalState.Waiting, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), null);

    [Fact]
    public async Task Get_runs_returns_the_kinds_defaults_and_history()
    {
        _dispatcher.Query(Arg.Any<GetTidyRuns>(), Arg.Any<CancellationToken>())
            .Returns(new List<TidyRunRow> { Run(4) });
        await using var app = await StartAsync(TidyProposalKind.Cover, TidyProposalKind.BookGenres, TidyProposalKind.Cover);

        var response = await app.GetTestClient().GetAsync("/api/tidy/runs");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["BookGenres", "Cover"], json.GetProperty("availableKinds").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(50, json.GetProperty("pilotBookLimit").GetInt32());
        Assert.Equal(1.00m, json.GetProperty("firstDollarLimit").GetDecimal());
        Assert.Equal(TidyRun.MaxDollarLimit, json.GetProperty("maxDollarLimit").GetDecimal());
        var run = json.GetProperty("runs")[0];
        Assert.Equal(4, run.GetProperty("id").GetInt32());
        Assert.Equal("Running", run.GetProperty("state").GetString());
        Assert.Equal("Cover", run.GetProperty("kind").GetString());
        Assert.Equal(1200, run.GetProperty("inputTokens").GetInt64());
        Assert.Equal(300, run.GetProperty("outputTokens").GetInt64());
        Assert.Equal(0.0042m, run.GetProperty("spentUsd").GetDecimal());
        Assert.Equal(["gpt-4o-mini"], run.GetProperty("unpricedModels").EnumerateArray().Select(e => e.GetString()));
        await _dispatcher.Received(1).Query(
            Arg.Is<GetTidyRuns>(q => q.Prices.ContainsKey("gpt-4o")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Get_runs_shows_a_run_without_a_dollar_limit_as_null()
    {
        _dispatcher.Query(Arg.Any<GetTidyRuns>(), Arg.Any<CancellationToken>())
            .Returns(new List<TidyRunRow> { Run(4) with { DollarLimit = null } });
        await using var app = await StartAsync(TidyProposalKind.Cover);

        var response = await app.GetTestClient().GetAsync("/api/tidy/runs");

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, json.GetProperty("runs")[0].GetProperty("dollarLimit").ValueKind);
    }

    [Theory]
    [InlineData("{\"kind\":\"Cover\",\"bookLimit\":50}")]
    [InlineData("{\"kind\":\"Cover\",\"dollarLimit\":null,\"bookLimit\":50}")]
    public async Task Post_runs_without_a_dollar_limit_starts_a_run_with_none_even_with_no_prices(string body)
    {
        _ai.Prices.Clear();
        _dispatcher.Send(Arg.Any<StartTidyRun>(), Arg.Any<CancellationToken>()).Returns(3);
        await using var app = await StartAsync(TidyProposalKind.Cover);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/tidy/runs")
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<StartTidyRun>(c => c.DollarLimit == null && c.BookLimit == 50), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Post_runs_with_a_dollar_limit_and_an_unpriced_model_is_a_400_naming_it()
    {
        _ai.DefaultProvider = AIProvider.AzureOpenAI;
        _ai.AzureOpenAI.Deployment = "books-gpt";
        await using var app = await StartAsync(TidyProposalKind.Cover);

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/runs",
            new { kind = "Cover", dollarLimit = 1m, bookLimit = 5 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var message = json.GetProperty("errors").GetProperty("dollarLimit")[0].GetString();
        Assert.Equal(
            "No price in AI:Prices for books-gpt, so a dollar limit cannot be kept. Leave the dollar limit blank to run to the book limit.",
            message);
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(StartTidyRun)!, default);
    }

    [Fact]
    public async Task Post_runs_with_a_dollar_limit_and_priced_models_is_a_201()
    {
        _ai.DefaultProvider = AIProvider.AzureOpenAI;
        _ai.AzureOpenAI.Deployment = "GPT-4o";
        _dispatcher.Send(Arg.Any<StartTidyRun>(), Arg.Any<CancellationToken>()).Returns(2);
        await using var app = await StartAsync(TidyProposalKind.Cover);

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/runs",
            new { kind = "Cover", dollarLimit = 1m, bookLimit = 5 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("Cover")]
    [InlineData("cover")]
    public async Task Post_runs_starts_a_run_and_returns_its_id(string kind)
    {
        _dispatcher.Send(Arg.Any<StartTidyRun>(), Arg.Any<CancellationToken>()).Returns(7);
        await using var app = await StartAsync(TidyProposalKind.Cover);

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/runs",
            new { kind, dollarLimit = 2.50m, bookLimit = 20 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(7, json.GetProperty("id").GetInt32());
        await _dispatcher.Received(1).Send(
            Arg.Is<StartTidyRun>(c => c.Kind == TidyProposalKind.Cover && c.DollarLimit == 2.50m && c.BookLimit == 20),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null, 1.0, 5, "kind")]
    [InlineData("", 1.0, 5, "kind")]
    [InlineData("Nonsense", 1.0, 5, "kind")]
    [InlineData("0", 1.0, 5, "kind")]
    [InlineData("Cover,BookGenres", 1.0, 5, "kind")]
    [InlineData("GenreMerge", 1.0, 5, "kind")] // defined, but no strategy registered
    [InlineData("Cover", 0.0, 5, "dollarLimit")]
    [InlineData("Cover", 0.004, 5, "dollarLimit")]
    [InlineData("Cover", -1.0, 5, "dollarLimit")]
    [InlineData("Cover", 10000.01, 5, "dollarLimit")]
    [InlineData("Cover", 1.0, 0, "bookLimit")]
    [InlineData("Cover", 1.0, -3, "bookLimit")]
    public async Task Post_runs_refuses_what_cannot_start(string? kind, double dollarLimit, int bookLimit, string field)
    {
        await using var app = await StartAsync(TidyProposalKind.Cover);

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/runs",
            new { kind, dollarLimit = (decimal)dollarLimit, bookLimit });

        await AssertInvalidAsync(response, field);
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(StartTidyRun)!, default);
    }

    [Fact]
    public async Task Post_runs_accepts_the_largest_dollar_limit()
    {
        _dispatcher.Send(Arg.Any<StartTidyRun>(), Arg.Any<CancellationToken>()).Returns(1);
        await using var app = await StartAsync(TidyProposalKind.Cover);

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/runs",
            new { kind = "Cover", dollarLimit = TidyRun.MaxDollarLimit, bookLimit = 1 });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Post_runs_without_a_json_body_is_a_415()
    {
        await using var app = await StartAsync(TidyProposalKind.Cover);

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/runs");

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task Post_runs_while_one_is_running_is_a_409_with_the_message()
    {
        _dispatcher.Send(Arg.Any<StartTidyRun>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("A tidy-up run is already running."));
        await using var app = await StartAsync(TidyProposalKind.Cover);

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/runs",
            new { kind = "Cover", dollarLimit = 1m, bookLimit = 5 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("A tidy-up run is already running.", json.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Stop_dispatches_and_answers_204()
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/runs/5/stop");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<StopTidyRun>(c => c.RunId == 5), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Stop_of_an_unknown_run_is_a_404()
    {
        _dispatcher.Send(Arg.Any<StopTidyRun>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Tidy-up run 9 not found."));
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/runs/9/stop");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Stop_of_an_ended_run_is_a_409_with_the_message()
    {
        _dispatcher.Send(Arg.Any<StopTidyRun>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("This run has already finished."));
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/runs/5/stop");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("This run has already finished.", json.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Get_proposals_without_filters_asks_for_all()
    {
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>())
            .Returns(new List<TidyProposalRow> { Proposal(2) });
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/tidy/proposals");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetTidyProposals>(q => q.Kind == null && q.State == null), Arg.Any<CancellationToken>());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("BookGenres", json[0].GetProperty("kind").GetString());
        Assert.Equal("Waiting", json[0].GetProperty("state").GetString());
    }

    [Fact]
    public async Task Get_proposals_passes_the_parsed_filters()
    {
        _dispatcher.Query(Arg.Any<GetTidyProposals>(), Arg.Any<CancellationToken>())
            .Returns(new List<TidyProposalRow>());
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/tidy/proposals?kind=cover&state=Accepted");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetTidyProposals>(q => q.Kind == TidyProposalKind.Cover && q.State == TidyProposalState.Accepted),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("kind=Nonsense", "kind")]
    [InlineData("kind=1", "kind")]
    [InlineData("state=Maybe", "state")]
    [InlineData("state=0,1", "state")]
    public async Task Get_proposals_refuses_an_unparseable_filter(string query, string field)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync($"/api/tidy/proposals?{query}");

        await AssertInvalidAsync(response, field);
        await _dispatcher.DidNotReceiveWithAnyArgs().Query(default(GetTidyProposals)!, default);
    }

    [Fact]
    public async Task Get_proposal_books_without_filters_asks_for_all_and_returns_the_summaries()
    {
        _dispatcher.Query(Arg.Any<GetTidyProposalBooks>(), Arg.Any<CancellationToken>())
            .Returns(new List<TidyProposalBook>
            {
                new(7, "Invented Tale", null, ["A. Writer"],
                    [new TidyProposalBookWork("Invented Tale", ["A. Writer"])], [2, 3]),
            });
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/tidy/proposals/books");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetTidyProposalBooks>(q => q.Kind == null && q.State == null), Arg.Any<CancellationToken>());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(7, json[0].GetProperty("bookId").GetInt32());
        Assert.Equal([2, 3], json[0].GetProperty("proposalIds").EnumerateArray().Select(e => e.GetInt32()));
        Assert.Equal("Invented Tale", json[0].GetProperty("works")[0].GetProperty("title").GetString());
    }

    [Fact]
    public async Task Get_proposal_books_passes_the_parsed_filters()
    {
        _dispatcher.Query(Arg.Any<GetTidyProposalBooks>(), Arg.Any<CancellationToken>())
            .Returns(new List<TidyProposalBook>());
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/tidy/proposals/books?kind=cover&state=Accepted");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetTidyProposalBooks>(q => q.Kind == TidyProposalKind.Cover && q.State == TidyProposalState.Accepted),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("kind=Nonsense", "kind")]
    [InlineData("kind=1", "kind")]
    [InlineData("state=Maybe", "state")]
    [InlineData("state=0,1", "state")]
    public async Task Get_proposal_books_refuses_an_unparseable_filter(string query, string field)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync($"/api/tidy/proposals/books?{query}");

        await AssertInvalidAsync(response, field);
        await _dispatcher.DidNotReceiveWithAnyArgs().Query(default(GetTidyProposalBooks)!, default);
    }

    [Theory]
    [InlineData("accept")]
    [InlineData("reject")]
    public async Task Decision_returns_the_result_whether_or_not_it_succeeded(string action)
    {
        var failure = TidyDecisionResult.Failure(4, "Already accepted.");
        _dispatcher.Send(Arg.Any<AcceptTidyProposal>(), Arg.Any<CancellationToken>()).Returns(failure);
        _dispatcher.Send(Arg.Any<RejectTidyProposal>(), Arg.Any<CancellationToken>()).Returns(failure);
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, $"/api/tidy/proposals/4/{action}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(4, json.GetProperty("id").GetInt32());
        Assert.False(json.GetProperty("succeeded").GetBoolean());
        Assert.Equal("Already accepted.", json.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Accept_and_reject_dispatch_their_own_command()
    {
        _dispatcher.Send(Arg.Any<AcceptTidyProposal>(), Arg.Any<CancellationToken>()).Returns(TidyDecisionResult.Success(6));
        _dispatcher.Send(Arg.Any<RejectTidyProposal>(), Arg.Any<CancellationToken>()).Returns(TidyDecisionResult.Success(8));
        await using var app = await StartAsync();

        await SendAsync(app, HttpMethod.Post, "/api/tidy/proposals/6/accept");
        await SendAsync(app, HttpMethod.Post, "/api/tidy/proposals/8/reject");

        await _dispatcher.Received(1).Send(Arg.Is<AcceptTidyProposal>(c => c.Id == 6), Arg.Any<CancellationToken>());
        await _dispatcher.Received(1).Send(Arg.Is<RejectTidyProposal>(c => c.Id == 8), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("accept")]
    [InlineData("reject")]
    public async Task Decision_on_an_unknown_proposal_is_a_404(string action)
    {
        _dispatcher.Send(Arg.Any<AcceptTidyProposal>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Tidy-up proposal 9 not found."));
        _dispatcher.Send(Arg.Any<RejectTidyProposal>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Tidy-up proposal 9 not found."));
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, $"/api/tidy/proposals/9/{action}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Accept_many_returns_one_result_per_id()
    {
        _dispatcher.Send(Arg.Any<AcceptTidyProposals>(), Arg.Any<CancellationToken>())
            .Returns(new List<TidyDecisionResult> { TidyDecisionResult.Success(1), TidyDecisionResult.Failure(2, "Gone.") });
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/proposals/accept", new { ids = new[] { 1, 2 } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<AcceptTidyProposals>(c => c.Ids.SequenceEqual(new[] { 1, 2 })), Arg.Any<CancellationToken>());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, json.GetArrayLength());
        Assert.True(json[0].GetProperty("succeeded").GetBoolean());
        Assert.Equal("Gone.", json[1].GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"ids\":null}")]
    [InlineData("{\"ids\":[]}")]
    [InlineData("{\"ids\":[1,0]}")]
    [InlineData("{\"ids\":[-4]}")]
    public async Task Accept_many_refuses_missing_empty_or_non_positive_ids(string body)
    {
        await using var app = await StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/tidy/proposals/accept")
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");

        var response = await app.GetTestClient().SendAsync(request);

        await AssertInvalidAsync(response, "ids");
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(AcceptTidyProposals)!, default);
    }

    [Fact]
    public async Task Reject_many_returns_one_result_per_id()
    {
        _dispatcher.Send(Arg.Any<RejectTidyProposals>(), Arg.Any<CancellationToken>())
            .Returns(new List<TidyDecisionResult> { TidyDecisionResult.Success(1), TidyDecisionResult.Failure(2, "Gone.") });
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/tidy/proposals/reject", new { ids = new[] { 1, 2 } });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<RejectTidyProposals>(c => c.Ids.SequenceEqual(new[] { 1, 2 })), Arg.Any<CancellationToken>());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, json.GetArrayLength());
        Assert.True(json[0].GetProperty("succeeded").GetBoolean());
        Assert.Equal("Gone.", json[1].GetProperty("error").GetString());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"ids\":null}")]
    [InlineData("{\"ids\":[]}")]
    [InlineData("{\"ids\":[1,0]}")]
    [InlineData("{\"ids\":[-4]}")]
    public async Task Reject_many_refuses_missing_empty_or_non_positive_ids(string body)
    {
        await using var app = await StartAsync();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/tidy/proposals/reject")
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");

        var response = await app.GetTestClient().SendAsync(request);

        await AssertInvalidAsync(response, "ids");
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(RejectTidyProposals)!, default);
    }
}
