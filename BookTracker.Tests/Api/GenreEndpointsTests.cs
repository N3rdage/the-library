using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Genres;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The genre endpoints behind a TestServer, with the queries and commands
// captured off a substituted dispatcher. The commands' own rules are covered by
// their handler tests; these cover the routes and how results map to statuses.
[Trait("Category", TestCategories.Unit)]
public class GenreEndpointsTests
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
        builder.Services.AddSingleton(TimeProvider.System);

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

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null)
    {
        await using var app = await StartAsync();
        return await app.GetTestClient().SendAsync(Send(method, path, body));
    }

    [Fact]
    public async Task List_returnsTheFlatGenresWithParentAndCounts()
    {
        IReadOnlyList<GenreListItem> rows =
        [
            new(1, "Fiction", null, 3, 1),
            new(2, "Crime", 1, 2, 0),
        ];
        _dispatcher.Query(Arg.Any<GetGenreList>(), Arg.Any<CancellationToken>()).Returns(rows);

        var response = await SendAsync(HttpMethod.Get, "/api/genres");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal(2, json.GetArrayLength());
        Assert.Equal(JsonValueKind.Null, json[0].GetProperty("parentGenreId").ValueKind);
        Assert.Equal(3, json[0].GetProperty("workCount").GetInt32());
        Assert.Equal(1, json[0].GetProperty("childCount").GetInt32());
        Assert.Equal("Crime", json[1].GetProperty("name").GetString());
        Assert.Equal(1, json[1].GetProperty("parentGenreId").GetInt32());
    }

    [Fact]
    public async Task Add_dispatchesAddGenreAndReturnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<AddGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Ok("Added \"Horror\"."));

        var response = await SendAsync(HttpMethod.Post, "/api/genres", new { name = "Horror" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Added \"Horror\".", (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddGenre>(c => c.Name == "Horror" && c.ParentGenreId == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Add_underAParent_passesTheParentId()
    {
        _dispatcher.Send(Arg.Any<AddGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Ok("Added \"Gothic\" under \"Horror\"."));

        var response = await SendAsync(HttpMethod.Post, "/api/genres", new { name = "Gothic", parentGenreId = 5 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<AddGenre>(c => c.Name == "Gothic" && c.ParentGenreId == 5), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("A genre needs a name.")]
    [InlineData("A genre named \"Horror\" already exists.")]
    public async Task Add_whenRefused_is409ProblemWithTheCommandsMessage(string message)
    {
        _dispatcher.Send(Arg.Any<AddGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Error(message));

        var response = await SendAsync(HttpMethod.Post, "/api/genres", new { name = " " });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(message, (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Add_withoutAName_is400Problem()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/genres", new { parentGenreId = 5 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddGenre>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rename_dispatchesRenameGenreAndReturnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<RenameGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Ok("Renamed."));

        var response = await SendAsync(HttpMethod.Put, "/api/genres/4/name", new { name = "Thriller" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Renamed.", (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<RenameGenre>(c => c.GenreId == 4 && c.NewName == "Thriller"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rename_whenRefused_is409ProblemWithTheCommandsMessage()
    {
        _dispatcher.Send(Arg.Any<RenameGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Error("A genre named \"Crime\" already exists."));

        var response = await SendAsync(HttpMethod.Put, "/api/genres/4/name", new { name = "Crime" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            "A genre named \"Crime\" already exists.",
            (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Rename_ofAMissingGenre_is404Problem()
    {
        _dispatcher.Send(Arg.Any<RenameGenre>(), Arg.Any<CancellationToken>()).Returns(GenreAdminResult.NotFound);

        var response = await SendAsync(HttpMethod.Put, "/api/genres/99/name", new { name = "Crime" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(
            GenreAdminResult.NotFound.ErrorMessage,
            (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Merge_dispatchesMergeGenreAndReturnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<MergeGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Ok("Merged."));

        var response = await SendAsync(HttpMethod.Post, "/api/genres/4/merge", new { targetGenreId = 7 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Merged.", (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<MergeGenre>(c => c.SourceGenreId == 4 && c.TargetGenreId == 7), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Merge_whenRefused_is409ProblemWithTheCommandsMessage()
    {
        _dispatcher.Send(Arg.Any<MergeGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Error("A genre cannot be merged into one of its own sub-genres."));

        var response = await SendAsync(HttpMethod.Post, "/api/genres/4/merge", new { targetGenreId = 8 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            "A genre cannot be merged into one of its own sub-genres.",
            (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Merge_whenAGenreIsGone_is404Problem()
    {
        _dispatcher.Send(Arg.Any<MergeGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.NotFound);

        var response = await SendAsync(HttpMethod.Post, "/api/genres/4/merge", new { targetGenreId = 99 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(
            GenreAdminResult.NotFound.ErrorMessage,
            (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Merge_withoutATarget_is400Problem()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/genres/4/merge", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergeGenre>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Delete_dispatchesDeleteGenreAndReturnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<DeleteGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Ok("Deleted."));

        var response = await SendAsync(HttpMethod.Delete, "/api/genres/4");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Deleted.", (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(Arg.Is<DeleteGenre>(c => c.GenreId == 4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Delete_ofAGenreInUse_is409ProblemWithTheCommandsMessage()
    {
        _dispatcher.Send(Arg.Any<DeleteGenre>(), Arg.Any<CancellationToken>())
            .Returns(GenreAdminResult.Error("\"Crime\" is still used by 2 works."));

        var response = await SendAsync(HttpMethod.Delete, "/api/genres/4");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            "\"Crime\" is still used by 2 works.",
            (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Delete_ofAMissingGenre_is404Problem()
    {
        _dispatcher.Send(Arg.Any<DeleteGenre>(), Arg.Any<CancellationToken>()).Returns(GenreAdminResult.NotFound);

        var response = await SendAsync(HttpMethod.Delete, "/api/genres/99");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
