using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Duplicates;
using BookTracker.Data;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Api;

// The Duplicates page's endpoints behind a TestServer, with the dispatcher stubbed.
[Trait("Category", TestCategories.Unit)]
public class DuplicateEndpointsTests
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
        app.CreateApiGroup().MapDuplicateEndpoints();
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

    private static DuplicateReport Report() => new(
        [new AuthorDuplicatePair(
            new DuplicateAuthorView(1, "Doug Preston", 3, null, null),
            new DuplicateAuthorView(2, "Douglas Preston", 1, null, null),
            new DismissalInfo(9, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), "same"),
            "Same surname and initial")],
        [], [],
        [new EditionDuplicatePair(
            new DuplicateEditionView(5, null, BookFormat.TradePaperback, "Penguin", null, 1, 10, "Dune"),
            new DuplicateEditionView(6, null, BookFormat.TradePaperback, "Penguin", null, 0, 10, "Dune"),
            null, "Same format")]);

    [Fact]
    public async Task Get_sweeps_then_queries_and_returns_the_report()
    {
        _dispatcher.Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>()).Returns(Report());
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/duplicates");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Received.InOrder(() =>
        {
            _dispatcher.Send(Arg.Any<SweepOrphanedDismissals>(), Arg.Any<CancellationToken>());
            _dispatcher.Query(Arg.Any<GetDuplicateReport>(), Arg.Any<CancellationToken>());
        });
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var author = json.GetProperty("authors")[0];
        Assert.Equal("Doug Preston", author.GetProperty("lower").GetProperty("name").GetString());
        Assert.Equal(9, author.GetProperty("dismissed").GetProperty("ignoredDuplicateId").GetInt32());
        Assert.Equal("TradePaperback", json.GetProperty("editions")[0].GetProperty("lower").GetProperty("format").GetString());
        Assert.Equal(0, json.GetProperty("works").GetArrayLength());
    }

    [Theory]
    [InlineData("Author", DuplicateEntityType.Author)]
    [InlineData("work", DuplicateEntityType.Work)]
    [InlineData("BOOK", DuplicateEntityType.Book)]
    [InlineData("Edition", DuplicateEntityType.Edition)]
    public async Task Post_dispatches_the_dismissal_with_the_parsed_type(string type, DuplicateEntityType expected)
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/duplicates/dismissals",
            new { type, idA = 7, idB = 3, note = "  different people  " });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<DismissDuplicatePair>(c => c.Type == expected && c.IdA == 7 && c.IdB == 3 && c.Note == "different people"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Post_without_a_note_sends_null()
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/duplicates/dismissals",
            new { type = "Book", idA = 1, idB = 2 });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<DismissDuplicatePair>(c => c.Note == null), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("Series", 1, 2, "type")]
    [InlineData("2", 1, 2, "type")]
    [InlineData("Author, Work", 1, 2, "type")]
    [InlineData("", 1, 2, "type")]
    [InlineData("Book", 4, 4, "idB")]
    [InlineData("Book", 0, 2, "idA")]
    [InlineData("Book", 1, -2, "idB")]
    public async Task Post_refuses_a_pair_it_cannot_name(string type, int idA, int idB, string field)
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/duplicates/dismissals", new { type, idA, idB });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(json.GetProperty("errors").TryGetProperty(field, out _));
        await _dispatcher.DidNotReceiveWithAnyArgs().Send(default(DismissDuplicatePair)!, default);
    }

    [Fact]
    public async Task Post_refuses_a_note_past_the_column_length()
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/duplicates/dismissals",
            new { type = "Book", idA = 1, idB = 2, note = new string('x', 1001) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_with_a_malformed_body_is_a_validation_problem()
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/duplicates/dismissals",
            new { type = "Book", idA = "one", idB = 2 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Post_maps_a_domain_refusal_to_a_conflict_problem()
    {
        _dispatcher.Send(Arg.Any<DismissDuplicatePair>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("Refused."));
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Post, "/api/duplicates/dismissals",
            new { type = "Book", idA = 1, idB = 2 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Refused.", json.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Delete_dispatches_the_restore()
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Delete, "/api/duplicates/dismissals/42");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<RestoreDismissedDuplicate>(c => c.IgnoredDuplicateId == 42), Arg.Any<CancellationToken>());
    }

    // The handler does nothing for an id that is gone, so an unknown id is the
    // same 204 as a first delete.
    [Fact]
    public async Task Delete_of_an_unknown_id_is_still_no_content()
    {
        await using var app = await StartAsync();

        var response = await SendAsync(app, HttpMethod.Delete, "/api/duplicates/dismissals/999999");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Writes_without_the_requested_with_header_are_refused()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().DeleteAsync("/api/duplicates/dismissals/1");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
