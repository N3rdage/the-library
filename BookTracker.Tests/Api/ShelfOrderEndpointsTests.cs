using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BookTracker.Application;
using BookTracker.Application.Shelf;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The shelf order endpoint behind a TestServer, with the query captured off a
// substituted dispatcher. The grouping and order are covered by the handler's tests.
[Trait("Category", TestCategories.Unit)]
public class ShelfOrderEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private async Task<HttpResponseMessage> GetAsync(string path)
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

        await using var app = builder.Build();
        app.UseRateLimiter();
        app.MapApi();
        await app.StartAsync();
        return await app.GetTestClient().GetAsync(path);
    }

    [Fact]
    public async Task Get_returnsTheShelfOrderView()
    {
        var view = new ShelfOrderView(2, 1,
        [
            new ShelfGenreGroup("Fiction",
            [
                new ShelfBook(7, "Guards! Guards!", "Pratchett, Terry", "Discworld", "8", 1989, ["Fantasy"]),
                new ShelfBook(8, "Emma", null, null, null, null, []),
            ]),
        ]);
        _dispatcher.Query(Arg.Any<GetShelfOrder>(), Arg.Any<CancellationToken>()).Returns(view);

        var response = await GetAsync("/api/shelf-order");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, json.GetProperty("totalBooks").GetInt32());
        Assert.Equal(1, json.GetProperty("booksWithSeveralGenres").GetInt32());
        var group = json.GetProperty("groups")[0];
        Assert.Equal("Fiction", group.GetProperty("genre").GetString());
        var first = group.GetProperty("books")[0];
        Assert.Equal(7, first.GetProperty("bookId").GetInt32());
        Assert.Equal("Pratchett, Terry", first.GetProperty("shelvedAs").GetString());
        Assert.Equal("8", first.GetProperty("seriesOrderLabel").GetString());
        Assert.Equal(1989, first.GetProperty("firstPublishedYear").GetInt32());
        Assert.Equal("Fantasy", first.GetProperty("alsoIn")[0].GetString());
        Assert.Equal(JsonValueKind.Null, group.GetProperty("books")[1].GetProperty("shelvedAs").ValueKind);
        await _dispatcher.Received(1).Query(Arg.Any<GetShelfOrder>(), Arg.Any<CancellationToken>());
    }
}
