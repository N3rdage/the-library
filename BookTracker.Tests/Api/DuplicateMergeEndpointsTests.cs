using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Authors;
using BookTracker.Application.Books;
using BookTracker.Application.Works;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The merge preview and merge endpoints behind a TestServer, with the dispatcher stubbed.
[Trait("Category", TestCategories.Unit)]
public class DuplicateMergeEndpointsTests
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
        app.CreateApiGroup().MapDuplicateMergeEndpoints();
        await app.StartAsync();
        return app;
    }

    private static Task<HttpResponseMessage> PostAsync(WebApplication app, string url, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return app.GetTestClient().SendAsync(request);
    }

    [Fact]
    public async Task Author_preview_returns_the_query_result()
    {
        var lower = new AuthorMergeDetail(2, "Doug Preston", null, null, 3, 1, ["Relic"], null);
        _dispatcher.Query(Arg.Any<GetAuthorMergePreview>(), Arg.Any<CancellationToken>())
            .Returns(new AuthorMergeLoadResult(lower, null, "Different canonicals."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/duplicates/authors/merge-preview?idA=5&idB=2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(Arg.Is<GetAuthorMergePreview>(q => q.IdA == 5 && q.IdB == 2), Arg.Any<CancellationToken>());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Doug Preston", json.GetProperty("lower").GetProperty("name").GetString());
        Assert.Equal("Different canonicals.", json.GetProperty("incompatibilityReason").GetString());
    }

    [Fact]
    public async Task Work_preview_returns_the_query_result()
    {
        var lower = new WorkMergeDetail(1, "Dune", null, "Frank Herbert", 1965, ["SF"], 2, ["Dune"], null, true);
        _dispatcher.Query(Arg.Any<GetWorkMergePreview>(), Arg.Any<CancellationToken>())
            .Returns(new WorkMergeLoadResult(lower, lower, null, 4));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/duplicates/works/merge-preview?idA=1&idB=2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(4, json.GetProperty("sharedBookCount").GetInt32());
        Assert.True(json.GetProperty("lower").GetProperty("hasSynopsis").GetBoolean());
    }

    [Fact]
    public async Task Edition_preview_returns_the_query_result()
    {
        var lower = new EditionMergeDetail(5, "9780441172719", BookFormat.TradePaperback, "Ace", null, DatePrecision.Day, 1, 10, "Dune", null);
        _dispatcher.Query(Arg.Any<GetEditionMergePreview>(), Arg.Any<CancellationToken>())
            .Returns(new EditionMergeLoadResult(lower, null, null));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/duplicates/editions/merge-preview?idA=5&idB=6");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("TradePaperback", json.GetProperty("lower").GetProperty("format").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("higher").ValueKind);
    }

    [Theory]
    [InlineData("authors", 0, 2, "idA")]
    [InlineData("works", 1, -2, "idB")]
    [InlineData("editions", 3, 3, "idB")]
    public async Task Previews_refuse_ids_that_cannot_name_a_pair(string kind, int idA, int idB, string field)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync($"/api/duplicates/{kind}/merge-preview?idA={idA}&idB={idB}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty(field, out _));
        await _dispatcher.DidNotReceiveWithAnyArgs().Query(default(GetAuthorMergePreview)!, default);
        await _dispatcher.DidNotReceiveWithAnyArgs().Query(default(GetWorkMergePreview)!, default);
        await _dispatcher.DidNotReceiveWithAnyArgs().Query(default(GetEditionMergePreview)!, default);
    }

    [Fact]
    public async Task Author_merge_dispatches_the_command_and_returns_the_result()
    {
        _dispatcher.Send(Arg.Any<MergeAuthors>(), Arg.Any<CancellationToken>())
            .Returns(new AuthorMergeResult(true, null, 3, 1, true, "King", "Bachman"));
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/duplicates/authors/merge", new { winnerId = 4, loserId = 9 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<MergeAuthors>(c => c.WinnerId == 4 && c.LoserId == 9), Arg.Any<CancellationToken>());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("winnerPromotedToCanonical").GetBoolean());
        Assert.Equal(3, json.GetProperty("worksReassigned").GetInt32());
    }

    [Fact]
    public async Task Work_merge_dispatches_the_command_and_returns_the_result()
    {
        _dispatcher.Send(Arg.Any<MergeWorks>(), Arg.Any<CancellationToken>())
            .Returns(new WorkMergeResult(true, null, 2, 1, 3, "Dune", "Dune (copy)"));
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/duplicates/works/merge", new { winnerId = 1, loserId = 2 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<MergeWorks>(c => c.WinnerId == 1 && c.LoserId == 2), Arg.Any<CancellationToken>());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, json.GetProperty("fieldsAutoFilled").GetInt32());
    }

    [Fact]
    public async Task Edition_merge_dispatches_the_command_and_returns_the_result()
    {
        _dispatcher.Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>())
            .Returns(new EditionMergeResult(true, null, 2, 1, "Ace 1990", "Ace"));
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/duplicates/editions/merge", new { winnerId = 5, loserId = 6 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<MergeEditions>(c => c.WinnerId == 5 && c.LoserId == 6), Arg.Any<CancellationToken>());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, json.GetProperty("copiesReassigned").GetInt32());
    }

    [Theory]
    [InlineData("authors", 0, 2, "winnerId")]
    [InlineData("works", 1, 0, "loserId")]
    [InlineData("editions", 7, 7, "loserId")]
    public async Task Merges_refuse_ids_that_cannot_name_a_pair(string kind, int winnerId, int loserId, string field)
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, $"/api/duplicates/{kind}/merge", new { winnerId, loserId });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty(field, out _));
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(MergeAuthors)!, default);
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(MergeWorks)!, default);
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(MergeEditions)!, default);
    }

    [Fact]
    public async Task Merge_with_a_malformed_body_is_a_validation_problem()
    {
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/duplicates/works/merge", new { winnerId = "one", loserId = 2 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_refused_author_merge_is_a_conflict_problem_with_the_message()
    {
        _dispatcher.Send(Arg.Any<MergeAuthors>(), Arg.Any<CancellationToken>())
            .Returns(new AuthorMergeResult(false, "Different canonicals.", 0, 0, false, null, null));
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/duplicates/authors/merge", new { winnerId = 1, loserId = 2 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Different canonicals.", json.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_refused_work_merge_is_a_conflict_problem()
    {
        _dispatcher.Send(Arg.Any<MergeWorks>(), Arg.Any<CancellationToken>())
            .Returns(new WorkMergeResult(false, "Different authors.", 0, 0, 0, null, null));
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/duplicates/works/merge", new { winnerId = 1, loserId = 2 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task A_refused_edition_merge_is_a_conflict_problem()
    {
        _dispatcher.Send(Arg.Any<MergeEditions>(), Arg.Any<CancellationToken>())
            .Returns(new EditionMergeResult(false, "Different books.", 0, 0, null, null));
        await using var app = await StartAsync();

        var response = await PostAsync(app, "/api/duplicates/editions/merge", new { winnerId = 1, loserId = 2 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
