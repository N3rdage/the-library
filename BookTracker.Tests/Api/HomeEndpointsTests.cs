using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Home;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The dashboard and app-info reads behind a TestServer, with the query answered
// by a substituted dispatcher.
[Trait("Category", TestCategories.Unit)]
public class HomeEndpointsTests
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

    [Fact]
    public async Task Dashboard_returnsTheTotalsAndTheTopLists()
    {
        _dispatcher.Query(Arg.Any<GetHomeDashboard>(), Arg.Any<CancellationToken>())
            .Returns(new HomeDashboard(
                42, 7,
                [new AuthorCount(3, "Stephen King", 12), new AuthorCount(5, "Iain Banks", 4)],
                [new GenreCount("Horror", 9)]));
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/home/dashboard");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(42, json.GetProperty("totalBooks").GetInt32());
        Assert.Equal(7, json.GetProperty("totalAuthors").GetInt32());
        var authors = json.GetProperty("topAuthors");
        Assert.Equal(2, authors.GetArrayLength());
        Assert.Equal(3, authors[0].GetProperty("canonicalAuthorId").GetInt32());
        Assert.Equal("Stephen King", authors[0].GetProperty("author").GetString());
        Assert.Equal(12, authors[0].GetProperty("count").GetInt32());
        var genres = json.GetProperty("topGenres");
        Assert.Equal("Horror", genres[0].GetProperty("genre").GetString());
        Assert.Equal(9, genres[0].GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task AppInfo_returnsTheBuildTheServerReports()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/app-info");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(BuildInfo.ShortSha, json.GetProperty("shortSha").GetString());
        Assert.Equal(BuildInfo.CommitUrl, json.GetProperty("commitUrl").GetString());
    }
}
