using System.Net;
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

// The collection recon list endpoint behind a TestServer, with the dispatcher stubbed.
[Trait("Category", TestCategories.Unit)]
public class ReconEndpointsTests
{
    private readonly IDispatcher _dispatcher = Substitute.For<IDispatcher>();

    private static readonly CollectionReconResult Sample = new(
        [new CollectionReconRow(7, "Zebra Stories", "Various authors (2)", "https://covers.example/z.jpg", 2, BookCollectionState.NotVerified)],
        SuspectedCount: 3, NotVerifiedCount: 1);

    public ReconEndpointsTests()
    {
        _dispatcher.Query(Arg.Any<GetCollectionRecon>(), Arg.Any<CancellationToken>()).Returns(Sample);
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.ConfigureHttpJsonOptions(ProgramSetup.ConfigureApiJson);
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton(_dispatcher);

        var app = builder.Build();
        app.CreateApiGroup().MapReconEndpoints();
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task GetCollections_withoutFilter_queriesBoth_andAnswersTheResult()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/recon/collections");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetCollectionRecon>(q => q.State == null), Arg.Any<CancellationToken>());
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(3, json.RootElement.GetProperty("suspectedCount").GetInt32());
        Assert.Equal(1, json.RootElement.GetProperty("notVerifiedCount").GetInt32());
        var row = json.RootElement.GetProperty("books")[0];
        Assert.Equal("NotVerified", row.GetProperty("state").GetString());
        Assert.Equal("Various authors (2)", row.GetProperty("authorName").GetString());
        Assert.Equal(2, row.GetProperty("workCount").GetInt32());
    }

    [Theory]
    [InlineData("suspected", BookCollectionState.Suspected)]
    [InlineData("NotVerified", BookCollectionState.NotVerified)]
    public async Task GetCollections_withAFilter_queriesThatState(string state, BookCollectionState expected)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync($"/api/recon/collections?state={state}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await _dispatcher.Received(1).Query(
            Arg.Is<GetCollectionRecon>(q => q.State == expected), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("Verified")]
    [InlineData("NothingSaid")]
    [InlineData("1")]
    [InlineData("Nonsense")]
    [InlineData("Suspected,NotVerified")]
    public async Task GetCollections_badFilter_is400(string state)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync($"/api/recon/collections?state={state}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await _dispatcher.DidNotReceive().Query(Arg.Any<GetCollectionRecon>(), Arg.Any<CancellationToken>());
    }
}
