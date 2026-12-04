using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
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
using NSubstitute;

namespace BookTracker.Tests.Api;

// The remove-work and reorder-works endpoints behind a TestServer, with the
// commands captured off a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class BookWorkEndpointsTests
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

    private static WorkDetail Work(int id) =>
        new(id, $"Work {id}", null, "Author", 1, "", []);

    private void BookWithWorks(params int[] workIds) =>
        _dispatcher.Query(new GetBookDetail(7), Arg.Any<CancellationToken>()).Returns(new BookDetail(
            7, "Book", BookCategory.Fiction, BookStatus.Unread, 0, null, null, DateTime.UtcNow,
            workIds.Select(Work).ToList(), [], [], null));

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal((int)status, (await ReadAsync(response)).GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Remove_dispatchesTheCommandAndAnswersTheTitle()
    {
        BookWithWorks(3, 4);
        _dispatcher.Send(Arg.Any<RemoveWorkFromBook>(), Arg.Any<CancellationToken>()).Returns("Work 4");
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/7/works/4"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Work 4", (await ReadAsync(response)).GetProperty("title").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<RemoveWorkFromBook>(c => c.BookId == 7 && c.WorkId == 4), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Remove_whenTheBookIsGone_is404Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/7/works/4"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RemoveWorkFromBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Remove_whenTheWorkIsNotOnTheBook_is404Problem()
    {
        BookWithWorks(3, 4);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/7/works/9"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RemoveWorkFromBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Remove_whenTheCommandFindsNothing_is404Problem()
    {
        BookWithWorks(3, 4);
        _dispatcher.Send(Arg.Any<RemoveWorkFromBook>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/7/works/4"));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Remove_theOnlyWork_is409Problem()
    {
        BookWithWorks(3);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/books/7/works/3"));

        await AssertProblemAsync(response, HttpStatusCode.Conflict);
        await _dispatcher.DidNotReceive().Send(Arg.Any<RemoveWorkFromBook>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reorder_dispatchesTheFullOrder()
    {
        _dispatcher.Send(Arg.Any<ReorderWorks>(), Arg.Any<CancellationToken>()).Returns(true);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Put, "/api/books/7/works/order", new { workIds = new[] { 4, 3, 5 } }));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<ReorderWorks>(c => c.BookId == 7 && c.OrderedWorkIds.SequenceEqual(new[] { 4, 3, 5 })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reorder_whenTheBookIsGone_is404Problem()
    {
        _dispatcher.Send(Arg.Any<ReorderWorks>(), Arg.Any<CancellationToken>()).Returns(false);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Put, "/api/books/7/works/order", new { workIds = new[] { 4, 3 } }));

        await AssertProblemAsync(response, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Reorder_withoutWorkIds_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Send(HttpMethod.Put, "/api/books/7/works/order", new { }));

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        await _dispatcher.DidNotReceive().Send(Arg.Any<ReorderWorks>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reorder_withoutABody_is400Problem()
    {
        await using var app = await StartAsync();

        var request = Send(HttpMethod.Put, "/api/books/7/works/order");
        request.Content = JsonContent.Create<object?>(null);
        var response = await app.GetTestClient().SendAsync(request);

        await AssertProblemAsync(response, HttpStatusCode.BadRequest);
        await _dispatcher.DidNotReceive().Send(Arg.Any<ReorderWorks>(), Arg.Any<CancellationToken>());
    }
}
