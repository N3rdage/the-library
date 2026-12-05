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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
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
        builder.Services.AddSingleton(Substitute.For<AIProviderFactory>(Substitute.For<IDispatcher>(), Options.Create(new AIOptions()), NullLoggerFactory.Instance));
        builder.Services.AddSingleton(TimeProvider.System);

        var app = builder.Build();
        app.UseRateLimiter();
        var api = app.MapApi();
        api.MapMethods("/throwaway", ["GET", "POST", "PUT", "PATCH", "DELETE"], () => Results.Ok());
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
    [InlineData("/api/online/isbn/123")]
    [InlineData("/api/lookups/isbn/123")]
    public async Task SameSiteGet_onARateLimitedRoute_isRefusedWith403(string path)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Request(HttpMethod.Get, path, "Sec-Fetch-Site", "same-site"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/online/isbn/123", "same-origin")]
    [InlineData("/api/online/isbn/123", "none")]
    [InlineData("/api/lookups/isbn/123", "same-origin")]
    [InlineData("/api/lookups/isbn/123", "none")]
    public async Task GetFromTheSameOriginOrTheAddressBar_reachesTheHandler(string path, string site)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Request(HttpMethod.Get, path, "Sec-Fetch-Site", site));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SameSiteGet_onARouteWithoutTheRateLimit_reachesTheHandler()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().SendAsync(
            Request(HttpMethod.Get, "/api/throwaway", "Sec-Fetch-Site", "same-site"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task WriteWithABearerToken_isRefusedWith403(string method)
    {
        await using var app = await StartAsync();
        var request = Request(new HttpMethod(method), "/api/throwaway", "X-Requested-With", "XMLHttpRequest");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer eyJ.token.sig");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("bearer token may only read", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("bearer eyJ.token.sig")]
    [InlineData("  Bearer eyJ.token.sig")]
    public async Task WriteWithABearerToken_isRefused_whateverTheSchemeCaseOrLeadingSpace(string authorization)
    {
        await using var app = await StartAsync();
        var request = Request(HttpMethod.Post, "/api/throwaway", "X-Requested-With", "XMLHttpRequest");
        request.Headers.TryAddWithoutValidation("Authorization", authorization);

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // The Easy Auth session token a bearer token can be exchanged for at
    // /.auth/login/aad travels in X-ZUMO-AUTH, with no Authorization header.
    [Fact]
    public async Task WriteWithAnEasyAuthSessionTokenHeader_isRefusedWith403()
    {
        await using var app = await StartAsync();
        var request = Request(HttpMethod.Post, "/api/throwaway", "X-Requested-With", "XMLHttpRequest");
        request.Headers.TryAddWithoutValidation("X-ZUMO-AUTH", "session-token");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // Bookshelf's calls, as ApiClient sends them: a GET with its bearer token
    // and no browser headers.
    [Theory]
    [InlineData("/api/throwaway", HttpStatusCode.OK)]
    [InlineData("/api/online/isbn/123", HttpStatusCode.BadRequest)]
    public async Task GetWithABearerToken_reachesTheHandler(string path, HttpStatusCode expected)
    {
        await using var app = await StartAsync();
        var request = Request(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer eyJ.token.sig");

        var response = await app.GetTestClient().SendAsync(request);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task GetWithNoBrowserHeaders_reachesTheHandler()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/api/online/isbn/123");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("cross-site")]
    [InlineData("same-site")]
    public async Task RefusedRequests_doNotUseUpTheOnlineLookupLimit(string site)
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        for (var i = 0; i <= OnlineEndpoints.PermitLimit; i++)
        {
            var refused = await client.SendAsync(
                Request(HttpMethod.Get, "/api/online/isbn/123", "Sec-Fetch-Site", site));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var own = await client.GetAsync("/api/online/isbn/123");

        Assert.Equal(HttpStatusCode.BadRequest, own.StatusCode);
    }
}
