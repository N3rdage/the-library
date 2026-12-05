using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Wishlist;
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

// The wishlist list and write endpoints behind a TestServer, with the commands
// captured off a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class WishlistEndpointsTests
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

    private static async Task AssertBadRequestProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(400, (await ReadAsync(response)).GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task List_returnsTheRows()
    {
        IReadOnlyList<WishlistRow> rows =
        [
            new(1, "Dune", "Frank Herbert", WishlistPriority.High, "9780441172719", null, null, null),
            new(2, "Emma", "Jane Austen", WishlistPriority.Low, null, null, "Austen", 3),
        ];
        _dispatcher.Query(Arg.Any<GetWishlist>(), Arg.Any<CancellationToken>()).Returns(rows);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Get, "/api/wishlist"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal(2, json.GetArrayLength());
        Assert.Equal("Dune", json[0].GetProperty("title").GetString());
        Assert.Equal("High", json[0].GetProperty("priority").GetString());
        Assert.Equal(3, json[1].GetProperty("seriesOrder").GetInt32());
    }

    [Fact]
    public async Task Add_dispatchesAddWishlistItemAndReturns201()
    {
        _dispatcher.Send(Arg.Any<AddWishlistItem>(), Arg.Any<CancellationToken>())
            .Returns(new WishlistItemResult(7, "Dune", "Frank Herbert", WishlistPriority.High, "9780441172719", null));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/wishlist",
            new { title = "Dune", author = "Frank Herbert", priority = "high", isbns = new[] { "9780441172719" } }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var json = await ReadAsync(response);
        Assert.Equal(7, json.GetProperty("id").GetInt32());
        Assert.Equal("High", json.GetProperty("priority").GetString());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddWishlistItem>(c => c.Title == "Dune" && c.Author == "Frank Herbert"
                && c.Priority == WishlistPriority.High && c.Isbns.SequenceEqual(new[] { "9780441172719" })),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Add_withOnlyATitle_defaultsToMediumAndNoIsbns()
    {
        _dispatcher.Send(Arg.Any<AddWishlistItem>(), Arg.Any<CancellationToken>())
            .Returns(new WishlistItemResult(8, "Emma", "Unknown", WishlistPriority.Medium, null, null));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/wishlist", new { title = "Emma" }));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<AddWishlistItem>(c => c.Priority == WishlistPriority.Medium && c.Isbns.Count == 0),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Add_withABlankTitle_is400Problem(string title)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/wishlist", new { title }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddWishlistItem>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("Urgent")]
    [InlineData("2")]
    [InlineData("1abc")]
    public async Task Add_withABadPriority_is400Problem(string priority)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/wishlist",
            new { title = "Dune", priority }));

        await AssertBadRequestProblemAsync(response);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddWishlistItem>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Remove_dispatchesRemoveWishlistItemAndReturns204()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Delete, "/api/wishlist/5"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(Arg.Is<RemoveWishlistItem>(c => c.ItemId == 5), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Bought_returnsTheNewBookId()
    {
        _dispatcher.Send(Arg.Any<MarkWishlistItemBought>(), Arg.Any<CancellationToken>()).Returns((int?)42);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/wishlist/5/bought"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(42, (await ReadAsync(response)).GetProperty("bookId").GetInt32());
        await _dispatcher.Received(1).Send(Arg.Is<MarkWishlistItemBought>(c => c.ItemId == 5), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Bought_onAMissingItem_is404Problem()
    {
        _dispatcher.Send(Arg.Any<MarkWishlistItemBought>(), Arg.Any<CancellationToken>()).Returns((int?)null);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Send(HttpMethod.Post, "/api/wishlist/5/bought"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
