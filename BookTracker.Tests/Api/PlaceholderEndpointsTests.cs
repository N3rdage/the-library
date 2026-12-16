using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Application.Series;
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
using NSubstitute.ExceptionExtensions;

namespace BookTracker.Tests.Api;

// The placeholder-volume endpoints behind a TestServer, with the query and
// command captured off a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class PlaceholderEndpointsTests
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

    private static HttpRequestMessage Post(string path, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");
        return request;
    }

    private static object ValidFill(string? isbn = "9780000000011") => new
    {
        title = "Real Title",
        authors = new[] { "Real Author" },
        isbn,
        format = "TradePaperback",
        datePrinted = "1999-05",
        publisher = "Real Press",
    };

    [Fact]
    public async Task Find_withAPlaceholder_returnsIt()
    {
        _dispatcher.Query(Arg.Any<FindPlaceholderVolume>(), Arg.Any<CancellationToken>())
            .Returns(new PlaceholderVolume(41, "Set, Volume 12", 12));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/series/7/placeholder?order=12");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(41, json.GetProperty("bookId").GetInt32());
        await _dispatcher.Received(1).Query(
            Arg.Is<FindPlaceholderVolume>(q => q.SeriesId == 7 && q.Order == 12), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Find_withNoPlaceholder_is204()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/series/7/placeholder?order=12");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Find_withoutAnOrder_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/series/7/placeholder");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Query(Arg.Any<FindPlaceholderVolume>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Fill_dispatchesTheCommandAndReturns204()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books/41/fill-placeholder", ValidFill()));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await _dispatcher.Received(1).Send(
            Arg.Is<FillPlaceholderVolume>(c => c.BookId == 41 && c.Title == "Real Title" && c.Isbn == "9780000000011"
                && c.Format == BookFormat.TradePaperback && c.DatePrinted == new DateOnly(1999, 5, 1)
                && c.DatePrintedPrecision == DatePrecision.Month && c.PublisherName == "Real Press"
                && c.Authors.Count == 1),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Fill_withoutAnIsbn_is400()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books/41/fill-placeholder", ValidFill(isbn: " ")));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<FillPlaceholderVolume>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Fill_whenTheBookIsNoLongerAPlaceholder_is409WithTheMessage()
    {
        _dispatcher.Send(Arg.Any<FillPlaceholderVolume>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("That book is no longer a placeholder."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books/41/fill-placeholder", ValidFill()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("That book is no longer a placeholder.", json.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Fill_aMissingBook_is404()
    {
        _dispatcher.Send(Arg.Any<FillPlaceholderVolume>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new NotFoundException("Book 41 not found."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/books/41/fill-placeholder", ValidFill()));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
