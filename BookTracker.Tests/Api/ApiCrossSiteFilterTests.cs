using System.Net;
using BookTracker.Application;
using BookTracker.Web;
using BookTracker.Web.Api;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace BookTracker.Tests.Api;

// The real /api group behind a TestServer. /api/online/isbn/123 answers 400
// from its handler (a malformed ISBN), so a 400 proves a request got past the
// filter; the throwaway POST stands in for the writes that do not exist yet.
[Trait("Category", TestCategories.Unit)]
public class ApiCrossSiteFilterTests
{
    private static async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddRateLimiter(ProgramSetup.ConfigureRateLimiter);
        builder.Services.AddSingleton(Substitute.For<IBookLookupService>());
        builder.Services.AddSingleton(Substitute.For<IDispatcher>());
        builder.Services.AddTransient<SeriesMatchService>();
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        app.UseRateLimiter();
        app.MapApi().MapPost("/throwaway", () => Results.Ok());
        await app.StartAsync();
        return app;
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? header = null, string? value = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (header is not null)
            request.Headers.Add(header, value);
        return request;
    }

    [Fact]
    public async Task PostWithoutXRequestedWith_isRefusedWith403()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(Request(HttpMethod.Post, "/api/throwaway"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task PostWithXRequestedWith_reachesTheHandler()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Request(HttpMethod.Post, "/api/throwaway", "X-Requested-With", "XMLHttpRequest"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CrossSiteGet_isRefusedWith403()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Request(HttpMethod.Get, "/api/online/isbn/123", "Sec-Fetch-Site", "cross-site"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task CrossSitePostWithXRequestedWith_isRefusedWith403()
    {
        await using var app = await StartAsync();
        var request = Request(HttpMethod.Post, "/api/throwaway", "Sec-Fetch-Site", "cross-site");
        request.Headers.Add("X-Requested-With", "XMLHttpRequest");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("same-origin")]
    [InlineData("same-site")]
    [InlineData("none")]
    public async Task GetFromTheSameSiteOrTheAddressBar_reachesTheHandler(string site)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Request(HttpMethod.Get, "/api/online/isbn/123", "Sec-Fetch-Site", site));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetWithNoBrowserHeaders_reachesTheHandler()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/online/isbn/123");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CrossSiteRequests_doNotUseUpTheOnlineLookupLimit()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i <= OnlineEndpoints.PermitLimit; i++)
        {
            var refused = await client.SendAsync(
                Request(HttpMethod.Get, "/api/online/isbn/123", "Sec-Fetch-Site", "cross-site"));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var own = await client.GetAsync("/api/online/isbn/123");

        Assert.Equal(HttpStatusCode.BadRequest, own.StatusCode);
    }
}
