using System.Net;
using System.Net.Http.Json;
using BookTracker.Application;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The real rate-limiter registration and the real route mapping behind a
// TestServer, with the providers and the dispatcher stubbed. Every request
// here is a 400 (a malformed ISBN or a blank author), so no stub is called;
// the limiter counts it all the same.
[Trait("Category", TestCategories.Unit)]
public class OnlineRateLimitTests
{
    internal static async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddRateLimiter(ProgramSetup.ConfigureRateLimiter);
        builder.Services.AddSingleton(Substitute.For<IBookLookupService>());
        builder.Services.AddSingleton(Substitute.For<IDispatcher>());
        builder.Services.AddTransient<SeriesMatchService>();
        builder.Services.AddSingleton(Substitute.For<AIProviderFactory>(Substitute.For<IDispatcher>(), Options.Create(new AIOptions()), NullLoggerFactory.Instance));
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        app.UseRateLimiter();
        app.MapApi();
        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task RequestsBeyondThePermitLimit_areRejectedWith429()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i < OnlineEndpoints.PermitLimit; i++)
        {
            var allowed = await client.GetAsync("/api/online/isbn/123");
            Assert.Equal(HttpStatusCode.BadRequest, allowed.StatusCode);
        }

        var rejected = await client.GetAsync("/api/online/isbn/123");

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
    }

    [Fact]
    public async Task TheProviderCallingLookups_shareTheOnlineWindow_andRankDoesNot()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i < OnlineEndpoints.PermitLimit; i++)
        {
            var allowed = await client.GetAsync("/api/lookups/isbn/123");
            Assert.Equal(HttpStatusCode.BadRequest, allowed.StatusCode);
        }

        var online = await client.GetAsync("/api/online/isbn/123");
        var search = await client.GetAsync("/api/lookups/search");
        var photo = new HttpRequestMessage(HttpMethod.Post, "/api/lookups/photo");
        photo.Headers.Add("X-Requested-With", "XMLHttpRequest");
        var rank = new HttpRequestMessage(HttpMethod.Post, "/api/lookups/photo/rank") { Content = JsonContent.Create(new { }) };
        rank.Headers.Add("X-Requested-With", "XMLHttpRequest");

        Assert.Equal(HttpStatusCode.TooManyRequests, online.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, search.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.SendAsync(photo)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(rank)).StatusCode);
    }

    [Fact]
    public async Task TheThreeRoutes_shareOneWindow()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i < OnlineEndpoints.PermitLimit; i++)
            await client.GetAsync("/api/online/isbn/123");

        var authorWorks = await client.GetAsync("/api/online/author-works");
        var workEditions = await client.GetAsync("/api/online/work-editions");

        Assert.Equal(HttpStatusCode.TooManyRequests, authorWorks.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, workEditions.StatusCode);
    }
}
