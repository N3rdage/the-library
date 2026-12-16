using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data.Models;
using BookTracker.Web;
using BookTracker.Web.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The Library list page's reads behind a TestServer, with the queries answered
// by a substituted dispatcher so each test can assert what was dispatched.
[Trait("Category", TestCategories.Unit)]
public class LibraryEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    public LibraryEndpointsTests()
    {
        _dispatcher.Query(Arg.Any<GetLibraryBooks>(), Arg.Any<CancellationToken>())
            .Returns(new LibraryBooksResult([], 0, 1, 1));
        _dispatcher.Query(Arg.Any<GetLibraryGroups>(), Arg.Any<CancellationToken>())
            .Returns(new List<GroupRow>());
    }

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

    private static LibraryFilter AllDefaults => new(null, null, 0, 0, 0, null, null);

    private async Task<HttpResponseMessage> GetAsync(string path)
    {
        await using var app = await StartAsync();
        return await app.GetTestClient().GetAsync(path);
    }

    private void AssertBooksDispatched(LibraryFilter filter, int page) =>
        _ = _dispatcher.Received(1).Query(
            Arg.Is<GetLibraryBooks>(x => x.Filter == filter && x.Page == page),
            Arg.Any<CancellationToken>());

    [Fact]
    public async Task Books_defaultRequest_buildsTheAllDefaultsFilterOnPageOne()
    {
        var response = await GetAsync("/api/library/books");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertBooksDispatched(AllDefaults, 1);
    }

    [Fact]
    public async Task Books_mapsEveryParameter()
    {
        var response = await GetAsync(
            "/api/library/books?q=dune&category=Fiction&genre=5&tag=3&series=7&status=Reading&author=Herbert&removed=true&page=2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertBooksDispatched(new LibraryFilter("dune", "Fiction", 5, 3, 7, "Herbert", BookStatus.Reading, true), 2);
    }

    [Fact]
    public async Task Books_variousParameterSetsTheVariousAuthorsFilter()
    {
        var response = await GetAsync("/api/library/books?various=true");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertBooksDispatched(AllDefaults with { VariousAuthors = true }, 1);
    }

    [Fact]
    public async Task Books_noGenreAndNoSeriesSentinelsPassThrough()
    {
        var response = await GetAsync("/api/library/books?genre=-1&series=-1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertBooksDispatched(AllDefaults with { GenreId = -1, SeriesId = -1 }, 1);
    }

    [Fact]
    public async Task Books_blankTextParametersBecomeNull()
    {
        await GetAsync("/api/library/books?q=%20&category=&author=");

        AssertBooksDispatched(AllDefaults, 1);
    }

    [Fact]
    public async Task Books_statusIsCaseInsensitive()
    {
        await GetAsync("/api/library/books?status=rEaDiNg");

        AssertBooksDispatched(AllDefaults with { Status = BookStatus.Reading }, 1);
    }

    [Theory]
    [InlineData("status=Nonsense", "status")]
    [InlineData("status=1", "status")]
    [InlineData("genre=-2", "genre")]
    [InlineData("series=-2", "series")]
    [InlineData("tag=-1", "tag")]
    public async Task Books_badParameter_is400NamingTheField(string query, string field)
    {
        var response = await GetAsync($"/api/library/books?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, (await ReadAsync(response)).GetProperty("errors").GetProperty(field).GetArrayLength());
        _ = _dispatcher.DidNotReceive().Query(Arg.Any<GetLibraryBooks>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=-3")]
    public async Task Books_pageBelowOne_becomesOne(string query)
    {
        await GetAsync($"/api/library/books?{query}");

        AssertBooksDispatched(AllDefaults, 1);
    }

    [Fact]
    public async Task Books_returnsTheResultWithItsClampedPage()
    {
        _dispatcher.Query(Arg.Any<GetLibraryBooks>(), Arg.Any<CancellationToken>())
            .Returns(new LibraryBooksResult([], 41, 3, 3));

        var response = await GetAsync("/api/library/books?page=99");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal(41, body.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, body.GetProperty("totalPages").GetInt32());
        Assert.Equal(3, body.GetProperty("page").GetInt32());
    }

    [Fact]
    public async Task Groups_defaultToAuthor()
    {
        var response = await GetAsync("/api/library/groups");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        _ = _dispatcher.Received(1).Query(
            Arg.Is<GetLibraryGroups>(x => x.Filter == AllDefaults && x.GroupBy == LibraryGroupBy.Author),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Groups_genreIsAcceptedCaseInsensitivelyWithFilters()
    {
        _dispatcher.Query(Arg.Any<GetLibraryGroups>(), Arg.Any<CancellationToken>())
            .Returns(new List<GroupRow> { new("4", "Fantasy", 9) });

        var response = await GetAsync("/api/library/groups?group=gEnRe&status=Read&genre=-1");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var expected = AllDefaults with { GenreId = -1, Status = BookStatus.Read };
        _ = _dispatcher.Received(1).Query(
            Arg.Is<GetLibraryGroups>(x => x.GroupBy == LibraryGroupBy.Genre && x.Filter == expected),
            Arg.Any<CancellationToken>());
        var first = (await ReadAsync(response))[0];
        Assert.Equal("4", first.GetProperty("key").GetString());
        Assert.Equal("Fantasy", first.GetProperty("label").GetString());
        Assert.Equal(9, first.GetProperty("count").GetInt32());
    }

    [Theory]
    [InlineData("group=None")]
    [InlineData("group=none")]
    [InlineData("group=Bogus")]
    [InlineData("group=1")]
    public async Task Groups_noneOrUnknownGroup_is400OnGroup(string query)
    {
        var response = await GetAsync($"/api/library/groups?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, (await ReadAsync(response)).GetProperty("errors").GetProperty("group").GetArrayLength());
        _ = _dispatcher.DidNotReceive().Query(Arg.Any<GetLibraryGroups>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Groups_badFilter_is400()
    {
        var response = await GetAsync("/api/library/groups?status=Nope");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(1, (await ReadAsync(response)).GetProperty("errors").GetProperty("status").GetArrayLength());
    }

    [Fact]
    public async Task FilterOptions_returnsTheQueryResult()
    {
        _dispatcher.Query(Arg.Any<GetLibraryFilterOptions>(), Arg.Any<CancellationToken>())
            .Returns(new LibraryFilterOptions(
                [new GenreOption(4, "Fantasy", null)], [new TagOption(2, "Signed")],
                [new SeriesOption(7, "Discworld")], ["Terry Pratchett"]));

        var response = await GetAsync("/api/library/filter-options");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsync(response);
        Assert.Equal("Fantasy", body.GetProperty("genres")[0].GetProperty("name").GetString());
        Assert.Equal("Signed", body.GetProperty("tags")[0].GetProperty("name").GetString());
        Assert.Equal("Discworld", body.GetProperty("series")[0].GetProperty("name").GetString());
        Assert.Equal("Terry Pratchett", body.GetProperty("authors")[0].GetString());
    }
}
