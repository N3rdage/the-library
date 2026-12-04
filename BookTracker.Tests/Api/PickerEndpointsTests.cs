using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Genres;
using BookTracker.Application.Publishers;
using BookTracker.Application.Series;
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

// The Add page's picker reference-data reads behind a TestServer, with the
// queries answered by a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class PickerEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(_dispatcher);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddRateLimiter(ProgramSetup.ConfigureRateLimiter);
        builder.Services.AddSingleton(Substitute.For<BookTracker.Web.Services.IBookLookupService>());
        builder.Services.AddTransient<BookTracker.Web.Services.SeriesMatchService>();

        var app = builder.Build();
        app.UseRateLimiter();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    [Fact]
    public async Task SeriesOptions_returnsTheQueryResult()
    {
        _dispatcher.Query(Arg.Any<GetSeriesOptions>(), Arg.Any<CancellationToken>())
            .Returns([new SeriesPickerOption(7, "Discworld", SeriesType.Series)]);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/series/options");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var first = (await ReadAsync(response))[0];
        Assert.Equal(7, first.GetProperty("id").GetInt32());
        Assert.Equal("Discworld", first.GetProperty("name").GetString());
        Assert.Equal("Series", first.GetProperty("type").GetString());
    }

    [Fact]
    public async Task PublisherOptions_returnsTheQueryResult()
    {
        _dispatcher.Query(Arg.Any<GetPublisherOptions>(), Arg.Any<CancellationToken>())
            .Returns([new PublisherOption(3, "Penguin")]);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/publishers/options");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var first = (await ReadAsync(response))[0];
        Assert.Equal(3, first.GetProperty("id").GetInt32());
        Assert.Equal("Penguin", first.GetProperty("name").GetString());
    }

    [Fact]
    public async Task GenreOptions_returnsTheQueryResult()
    {
        _dispatcher.Query(Arg.Any<GetGenreOptions>(), Arg.Any<CancellationToken>())
            .Returns([new GenrePickerOption(4, "Fantasy", 1, "Fiction")]);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/genres/options");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var first = (await ReadAsync(response))[0];
        Assert.Equal("Fantasy", first.GetProperty("name").GetString());
        Assert.Equal("Fiction", first.GetProperty("parentName").GetString());
        Assert.Equal(1, first.GetProperty("parentGenreId").GetInt32());
    }

    [Fact]
    public async Task WorkSearch_asksForTwentyWithNoBookExcluded()
    {
        _dispatcher.Query(Arg.Any<SearchWorks>(), Arg.Any<CancellationToken>())
            .Returns([new WorkSearchResult(9, "Mort", null, "Terry Pratchett", 1987, 1)]);
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/works/search?q=mor");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Mort", (await ReadAsync(response))[0].GetProperty("title").GetString());
        await _dispatcher.Received(1).Query(
            Arg.Is<SearchWorks>(q => q.Query == "mor" && q.ExcludeBookId == null && q.Max == 20),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WorkSearch_withABookId_excludesTheWorksAlreadyOnThatBook()
    {
        _dispatcher.Query(Arg.Any<SearchWorks>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<WorkSearchResult>());
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/works/search?q=mor&bookId=7");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(
            Arg.Is<SearchWorks>(q => q.Query == "mor" && q.ExcludeBookId == 7 && q.Max == 20),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WorkSearch_aOneCharacterQuery_isPassedOnAsTheAddPageDoes()
    {
        _dispatcher.Query(Arg.Any<SearchWorks>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<WorkSearchResult>());
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/works/search?q=m");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, (await ReadAsync(response)).GetArrayLength());
    }

    [Theory]
    [InlineData("/api/works/search")]
    [InlineData("/api/works/search?q=")]
    [InlineData("/api/works/search?q=%20%20")]
    public async Task WorkSearch_blankOrMissingQuery_is400OnQ(string path)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, (await ReadAsync(response)).GetProperty("errors").GetProperty("q").GetArrayLength());
        await _dispatcher.DidNotReceive().Query(Arg.Any<SearchWorks>(), Arg.Any<CancellationToken>());
    }
}
