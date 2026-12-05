using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Authors;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The author list, detail and admin write endpoints behind a TestServer, with the
// queries and commands answered by a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class AuthorEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddRateLimiter(ProgramSetup.ConfigureRateLimiter);
        builder.Services.AddSingleton(_dispatcher);
        builder.Services.AddSingleton(Substitute.For<IBookLookupService>());
        builder.Services.AddTransient<SeriesMatchService>();
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);

        var app = builder.Build();
        app.UseRateLimiter();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    private static HttpRequestMessage Send(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = JsonContent.Create(body);
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<JsonElement> AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await ReadAsync(response);
        Assert.Equal((int)status, body.GetProperty("status").GetInt32());
        return body;
    }

    private static AuthorDetailResult Detail(int id) =>
        new(new AuthorHeader(id, "Name", null, null), AuthorDetail.Empty, [new CanonicalCandidate(9, "Other")]);

    private void ExistingAuthors(params int[] ids)
    {
        foreach (var id in ids)
            _dispatcher.Query(Arg.Is<GetAuthorDetail>(q => q.AuthorId == id), Arg.Any<CancellationToken>())
                .Returns(Detail(id));
    }

    [Fact]
    public async Task GetList_returnsTheRows()
    {
        _dispatcher.Query(Arg.Any<GetAuthorList>(), Arg.Any<CancellationToken>()).Returns(
            (IReadOnlyList<AuthorRow>)[new AuthorRow(1, "King", null, null, ["Bachman"], 3, 2, 1, false)]);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/authors"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await ReadAsync(response);
        Assert.Equal("King", rows[0].GetProperty("name").GetString());
        Assert.Equal("Bachman", rows[0].GetProperty("aliasNames")[0].GetString());
        Assert.Equal(3, rows[0].GetProperty("workCount").GetInt32());
    }

    [Fact]
    public async Task GetDetail_returnsHeaderDetailAndCandidates()
    {
        _dispatcher.Query(Arg.Is<GetAuthorDetail>(q => q.AuthorId == 4), Arg.Any<CancellationToken>()).Returns(
            new AuthorDetailResult(
                new AuthorHeader(4, "King", null, null),
                new AuthorDetail(
                    [new WorkRow(1, "It", null, null, "1986", "Series", SeriesType.Series, "1", [new BookRef(2, "It")])],
                    [new BookSummaryRow(2, "It", null, 1, 1)],
                    ["Bachman"]),
                [new CanonicalCandidate(9, "Other")]));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/authors/4"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("King", body.GetProperty("header").GetProperty("name").GetString());
        Assert.Equal("Bachman", body.GetProperty("detail").GetProperty("aliasNames")[0].GetString());
        Assert.Equal("Series", body.GetProperty("detail").GetProperty("works")[0].GetProperty("seriesType").GetString());
        Assert.Equal(9, body.GetProperty("canonicalCandidates")[0].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task GetDetail_forAMissingAuthor_is404Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/authors/4"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Rename_dispatchesTheTrimmedNameAndReturnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<RenameAuthor>(), Arg.Any<CancellationToken>())
            .Returns(AuthorAdminResult.Ok("Renamed to \"Ann\"."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/authors/4/name", new { name = "  Ann " }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Renamed to \"Ann\".", (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<RenameAuthor>(c => c.AuthorId == 4 && c.NewName == "Ann"), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Rename_withABlankName_is400Problem(string name)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/authors/4/name", new { name }));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RenameAuthor>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rename_withANameOverTheLimit_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/authors/4/name",
            new { name = new string('a', AuthorEndpoints.NameMaxLength + 1) }));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RenameAuthor>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rename_whenTheNameClashes_is409WithTheMessage()
    {
        _dispatcher.Send(Arg.Any<RenameAuthor>(), Arg.Any<CancellationToken>())
            .Returns(AuthorAdminResult.Error("An author named \"Ann\" already exists."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/authors/4/name", new { name = "Ann" }));

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("An author named \"Ann\" already exists.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Rename_forAMissingAuthor_is404Problem()
    {
        _dispatcher.Send(Arg.Any<RenameAuthor>(), Arg.Any<CancellationToken>()).Returns(AuthorAdminResult.NoOp);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Put, "/api/authors/4/name", new { name = "Ann" }));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AliasOf_dispatchesTheCommandAndReturnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<MarkAuthorAsAliasOf>(), Arg.Any<CancellationToken>())
            .Returns(AuthorAdminResult.Ok("Now an alias."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/authors/4/alias-of", new { canonicalAuthorId = 7 }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Now an alias.", (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<MarkAuthorAsAliasOf>(c => c.AliasId == 4 && c.CanonicalId == 7), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AliasOf_toItself_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/authors/4/alias-of", new { canonicalAuthorId = 4 }));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        await _dispatcher.DidNotReceive().Send(Arg.Any<MarkAuthorAsAliasOf>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AliasOf_withAMissingBodyField_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/authors/4/alias-of", new { }));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        await _dispatcher.DidNotReceive().Send(Arg.Any<MarkAuthorAsAliasOf>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AliasOf_whenTheTargetIsMissing_is404Problem()
    {
        _dispatcher.Send(Arg.Any<MarkAuthorAsAliasOf>(), Arg.Any<CancellationToken>()).Returns(AuthorAdminResult.NoOp);
        ExistingAuthors(4);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/authors/4/alias-of", new { canonicalAuthorId = 7 }));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task AliasOf_whenBothExistButNothingChanges_is409Problem()
    {
        _dispatcher.Send(Arg.Any<MarkAuthorAsAliasOf>(), Arg.Any<CancellationToken>()).Returns(AuthorAdminResult.NoOp);
        ExistingAuthors(4, 7);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/authors/4/alias-of", new { canonicalAuthorId = 7 }));

        await AssertProblemAsync(response, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Promote_returnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<PromoteAuthorToCanonical>(), Arg.Any<CancellationToken>())
            .Returns(AuthorAdminResult.Ok("Promoted."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/authors/4/promote"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Promoted.", (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(Arg.Is<PromoteAuthorToCanonical>(c => c.AuthorId == 4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Promote_forAnAlreadyCanonicalAuthor_is409Problem()
    {
        _dispatcher.Send(Arg.Any<PromoteAuthorToCanonical>(), Arg.Any<CancellationToken>()).Returns(AuthorAdminResult.NoOp);
        ExistingAuthors(4);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/authors/4/promote"));

        await AssertProblemAsync(response, HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Promote_forAMissingAuthor_is404Problem()
    {
        _dispatcher.Send(Arg.Any<PromoteAuthorToCanonical>(), Arg.Any<CancellationToken>()).Returns(AuthorAdminResult.NoOp);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/authors/4/promote"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_returnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<DeleteAuthor>(), Arg.Any<CancellationToken>())
            .Returns(AuthorAdminResult.Ok("Deleted \"Ann\"."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/authors/4"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Deleted \"Ann\".", (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(Arg.Is<DeleteAuthor>(c => c.AuthorId == 4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Delete_ofAnAuthorInUse_is409WithTheRefusal()
    {
        _dispatcher.Send(Arg.Any<DeleteAuthor>(), Arg.Any<CancellationToken>())
            .Returns(AuthorAdminResult.Error("\"Ann\" is credited on 2 works, so it can't be deleted."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/authors/4"));

        var problem = await AssertProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Contains("credited on 2 works", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Delete_ofAMissingAuthor_is404Problem()
    {
        _dispatcher.Send(Arg.Any<DeleteAuthor>(), Arg.Any<CancellationToken>()).Returns(AuthorAdminResult.NoOp);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/authors/4"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }
}
