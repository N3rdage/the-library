using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Publishers;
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

// The publisher endpoints behind a TestServer, with the queries and commands
// captured off a substituted dispatcher. The commands' own rules are covered by
// their handler tests; these cover the routes and how results map to statuses.
[Trait("Category", TestCategories.Unit)]
public class PublisherEndpointsTests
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
    public async Task List_returnsThePublishersWithEditionCounts()
    {
        IReadOnlyList<PublisherRow> rows = [new(1, "Allen & Unwin", 4), new(2, "Penguin", 0)];
        _dispatcher.Query(Arg.Any<GetPublisherList>(), Arg.Any<CancellationToken>()).Returns(rows);

        var response = await SendAsync(HttpMethod.Get, "/api/publishers");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal(2, json.GetArrayLength());
        Assert.Equal("Allen & Unwin", json[0].GetProperty("name").GetString());
        Assert.Equal(4, json[0].GetProperty("editionCount").GetInt32());
        Assert.Equal("Penguin", json[1].GetProperty("name").GetString());
        Assert.Equal(0, json[1].GetProperty("editionCount").GetInt32());
    }

    [Fact]
    public async Task Editions_returnsTheEditionsOfThePublisher()
    {
        _dispatcher.Query(Arg.Any<GetPublisherEditions>(), Arg.Any<CancellationToken>())
            .Returns(new PublisherDetail([new EditionRow(9, 3, "Dune", "9780441013593", BookFormat.TradePaperback, null, null, 2)]));

        var response = await SendAsync(HttpMethod.Get, "/api/publishers/5/editions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var editions = (await ReadAsync(response)).GetProperty("editions");
        Assert.Equal(1, editions.GetArrayLength());
        Assert.Equal("Dune", editions[0].GetProperty("bookTitle").GetString());
        Assert.Equal(2, editions[0].GetProperty("copyCount").GetInt32());
        await _dispatcher.Received(1).Query(
            Arg.Is<GetPublisherEditions>(q => q.PublisherId == 5), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Editions_ofAnUnknownPublisher_isAnEmptyList()
    {
        _dispatcher.Query(Arg.Any<GetPublisherEditions>(), Arg.Any<CancellationToken>())
            .Returns(PublisherDetail.Empty);

        var response = await SendAsync(HttpMethod.Get, "/api/publishers/99/editions");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await ReadAsync(response)).GetProperty("editions").GetArrayLength());
    }

    [Fact]
    public async Task Rename_dispatchesRenamePublisherAndReturnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<RenamePublisher>(), Arg.Any<CancellationToken>())
            .Returns(PublisherAdminResult.Done("Renamed to \"Penguin\"."));

        var response = await SendAsync(HttpMethod.Put, "/api/publishers/4/name", new { name = "Penguin" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Renamed to \"Penguin\".", (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<RenamePublisher>(c => c.PublisherId == 4 && c.NewName == "Penguin"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rename_toATakenName_is409ProblemWithTheCommandsMessage()
    {
        const string message = "A publisher named \"Penguin\" already exists. Use the merge action to combine them.";
        _dispatcher.Send(Arg.Any<RenamePublisher>(), Arg.Any<CancellationToken>())
            .Returns(PublisherAdminResult.Refused(message));

        var response = await SendAsync(HttpMethod.Put, "/api/publishers/4/name", new { name = "Penguin" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(message, (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Rename_toABlankName_is409WithoutDispatching(string name)
    {
        var response = await SendAsync(HttpMethod.Put, "/api/publishers/4/name", new { name });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RenamePublisher>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Rename_ofAMissingPublisher_is404Problem()
    {
        _dispatcher.Send(Arg.Any<RenamePublisher>(), Arg.Any<CancellationToken>()).Returns(PublisherAdminResult.NoOp);

        var response = await SendAsync(HttpMethod.Put, "/api/publishers/99/name", new { name = "Penguin" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Rename_withoutAName_is400Problem()
    {
        var response = await SendAsync(HttpMethod.Put, "/api/publishers/4/name", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RenamePublisher>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Merge_dispatchesMergePublishersAndReturnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<MergePublishers>(), Arg.Any<CancellationToken>())
            .Returns(PublisherAdminResult.Done("Merged."));

        var response = await SendAsync(HttpMethod.Post, "/api/publishers/4/merge", new { targetPublisherId = 7 });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Merged.", (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<MergePublishers>(c => c.SourceId == 4 && c.TargetId == 7), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Merge_intoItself_is409WithoutDispatching()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/publishers/4/merge", new { targetPublisherId = 4 });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergePublishers>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Merge_whenAPublisherIsGone_is404Problem()
    {
        _dispatcher.Send(Arg.Any<MergePublishers>(), Arg.Any<CancellationToken>()).Returns(PublisherAdminResult.NoOp);

        var response = await SendAsync(HttpMethod.Post, "/api/publishers/4/merge", new { targetPublisherId = 99 });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Merge_withoutATarget_is400Problem()
    {
        var response = await SendAsync(HttpMethod.Post, "/api/publishers/4/merge", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<MergePublishers>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Delete_dispatchesDeleteUnusedPublisherAndReturnsTheMessage()
    {
        _dispatcher.Send(Arg.Any<DeleteUnusedPublisher>(), Arg.Any<CancellationToken>())
            .Returns(PublisherAdminResult.Done("Deleted unused publisher \"Penguin\"."));

        var response = await SendAsync(HttpMethod.Delete, "/api/publishers/4");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            "Deleted unused publisher \"Penguin\".",
            (await ReadAsync(response)).GetProperty("message").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<DeleteUnusedPublisher>(c => c.PublisherId == 4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Delete_ofAPublisherInUse_is409ProblemWithTheCommandsMessage()
    {
        const string message = "Can't delete \"Penguin\" — 2 editions still reference it. Merge it into another publisher instead.";
        _dispatcher.Send(Arg.Any<DeleteUnusedPublisher>(), Arg.Any<CancellationToken>())
            .Returns(PublisherAdminResult.Refused(message));

        var response = await SendAsync(HttpMethod.Delete, "/api/publishers/4");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(message, (await ReadAsync(response)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Delete_ofAMissingPublisher_is404Problem()
    {
        _dispatcher.Send(Arg.Any<DeleteUnusedPublisher>(), Arg.Any<CancellationToken>())
            .Returns(PublisherAdminResult.NoOp);

        var response = await SendAsync(HttpMethod.Delete, "/api/publishers/99");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
