using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Series;
using BookTracker.Data;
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

// The book-set endpoints behind a TestServer, with the query and command
// captured off a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class BookSetEndpointsTests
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

    private static object ValidAdd() => new
    {
        seriesName = "Man, Myth & Magic",
        seriesType = "Series",
        contributors = new[] { new { name = "Richard Cavendish", role = "Editor" } },
        format = "Hardcover",
        condition = "Good",
        category = "NonFiction",
        range = "1-22",
    };

    [Fact]
    public async Task Preview_dispatchesTheQueryAndReturnsItsResult()
    {
        _dispatcher.Query(Arg.Any<PreviewBookSet>(), Arg.Any<CancellationToken>())
            .Returns(new BookSetPreview(20, [3, 4], "Set, Volume 1", "Set, Volume 22"));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/book-sets/preview", new { seriesName = "Set", range = "1-22" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(20, json.GetProperty("count").GetInt32());
        Assert.Equal(4, json.GetProperty("existingVolumes")[1].GetInt32());
        Assert.Equal("Set, Volume 22", json.GetProperty("lastTitle").GetString());
        await _dispatcher.Received(1).Query(
            Arg.Is<PreviewBookSet>(q => q.SeriesName == "Set" && q.SeriesId == null && q.Range == "1-22"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Preview_withBothASeriesIdAndAName_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/book-sets/preview", new { seriesId = 4, seriesName = "Set", range = "1-3" }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Query(Arg.Any<PreviewBookSet>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Preview_withUnreadableRange_is409WithTheMessage()
    {
        _dispatcher.Query(Arg.Any<PreviewBookSet>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("Volume numbers start at 1."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Post("/api/book-sets/preview", new { seriesName = "Set", range = "0" }));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Volume numbers start at 1.", json.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Add_dispatchesTheCommandAndReturns201()
    {
        _dispatcher.Send(Arg.Any<AddBookSet>(), Arg.Any<CancellationToken>()).Returns(new AddBookSetResult(8, 22));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/book-sets", ValidAdd()));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/series/8", response.Headers.Location?.OriginalString);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(22, json.GetProperty("added").GetInt32());
        await _dispatcher.Received(1).Send(
            Arg.Is<AddBookSet>(c => c.SeriesName == "Man, Myth & Magic" && c.Range == "1-22"
                && c.Contributors.Count == 1 && c.Contributors[0].Name == "Richard Cavendish"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Add_withoutASeriesChoice_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/book-sets", new
        {
            seriesType = "Series",
            contributors = new[] { new { name = "A", role = "Author" } },
            format = "Hardcover",
            condition = "Good",
            category = "Fiction",
            range = "1-3",
        }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddBookSet>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Add_withANullContributor_is400Problem()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/book-sets", new
        {
            seriesName = "Set",
            seriesType = "Series",
            contributors = new object?[] { null },
            format = "Hardcover",
            condition = "Good",
            category = "Fiction",
            range = "1-3",
        }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Send(Arg.Any<AddBookSet>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Add_whenTheNameIsTaken_is409()
    {
        _dispatcher.Send(Arg.Any<AddBookSet>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new DomainRuleException("A series named “Set” already exists."));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Post("/api/book-sets", ValidAdd()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}
