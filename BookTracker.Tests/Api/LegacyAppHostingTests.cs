using System.Net;
using BookTracker.Tests.E2E;
using BookTracker.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace BookTracker.Tests.Api;

/// <summary>
/// The full ProgramSetup host on a random Kestrel port, built from the browser
/// tests' command line so static assets (blazor.web.js, the service workers)
/// are served. No database: every request here is answered without one.
/// </summary>
public sealed class LegacyAppHostFixture : IAsyncLifetime
{
    private WebApplication? _app;

    public HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        _app = ProgramSetup.Build(PlaywrightFixture.HostArgs);
        await _app.StartAsync();

        var addresses = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()
            ?? throw new InvalidOperationException("Server has no addresses feature");
        Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(addresses.Addresses.First()),
        };
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}

[Trait("Category", TestCategories.Unit)]
public sealed class LegacyAppHostingTests(LegacyAppHostFixture host) : IClassFixture<LegacyAppHostFixture>
{
    private HttpClient Client => host.Client;

    // A rendered page also carries Blazor's own frame-ancestors header for the
    // interactive render mode, so this reads the policy SecurityHeaders set.
    private static string? Csp(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Content-Security-Policy", out var values)
            ? values.FirstOrDefault(v => v.StartsWith("default-src", StringComparison.Ordinal))
            : null;

    [Theory]
    [InlineData("/", "/legacy/")]
    [InlineData("/books?x=1", "/legacy/books?x=1")]
    [InlineData("/series/7", "/legacy/series/7")]
    [InlineData("/legacy", "/legacy/")]
    [InlineData("/legacyfoo", "/legacy/legacyfoo")]
    [InlineData("/_framework/blazor.web.js", "/legacy/_framework/blazor.web.js")]
    public async Task AnAddressTheRootDoesNotKeep_is302dUnderLegacy(string url, string location)
    {
        var response = await Client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(location, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task TheRootRedirect_carriesTheNonceCsp()
    {
        var response = await Client.GetAsync("/books");

        Assert.Matches(@"script-src 'self' 'nonce-[A-Za-z0-9+/]{22}=='", Csp(response));
    }

    [Theory]
    [InlineData("/legacy/nope")]
    [InlineData("/legacy/books/nope/nope")]
    public async Task ABlazorPageUnderLegacy_rendersWithTheBaseAndTheNonceCsp(string url)
    {
        var response = await Client.GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("wandered off the shelf", html);
        Assert.Contains("<base href=\"/legacy/\"", html);
        Assert.Contains("<link rel=\"manifest\" href=\"manifest.webmanifest\" crossorigin=\"use-credentials\"", html);
        Assert.Matches(@"script-src 'self' 'nonce-[A-Za-z0-9+/]{22}=='", Csp(response));
    }

    [Fact]
    public async Task AMissingApiAddress_isABare404_notRedirectedOrRendered()
    {
        var response = await Client.GetAsync("/api/nope");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.DoesNotContain("wandered off the shelf", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/warmup")]
    [InlineData("/openapi/v1.json")]
    [InlineData("/app/")]
    [InlineData("/.auth/me")]
    public async Task ThePathsTheRootKeeps_areNotRedirected(string url)
    {
        var response = await Client.GetAsync(url);

        Assert.NotEqual(HttpStatusCode.Found, response.StatusCode);
    }

    [Theory]
    [InlineData("/icons/icon.svg")]
    [InlineData("/legacy/icons/icon.svg")]
    [InlineData("/legacy/_framework/blazor.web.js")]
    public async Task StaticAssets_areServed(string url)
    {
        var response = await Client.GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/manifest.webmanifest")]
    [InlineData("/legacy/manifest.webmanifest")]
    public async Task TheManifest_startsAndIsScopedUnderLegacy(string url)
    {
        var response = await Client.GetAsync(url);
        var manifest = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"start_url\": \"/legacy/\"", manifest);
        Assert.Contains("\"scope\": \"/legacy/\"", manifest);
    }

    [Fact]
    public async Task TheRootServiceWorker_isTheRetiredOne()
    {
        var response = await Client.GetAsync("/service-worker.js");
        var script = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache);
        Assert.Contains("self.registration.unregister()", script);
        Assert.DoesNotContain("addEventListener('fetch'", script);
    }

    [Fact]
    public async Task TheLegacyServiceWorker_isTheRealOne()
    {
        var response = await Client.GetAsync("/legacy/service-worker.js");
        var script = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoCache);
        Assert.Contains("addEventListener('fetch'", script);
        Assert.DoesNotContain("self.registration.unregister()", script);
    }

    [Fact]
    public async Task TheVueAppIsNotServedUnderLegacy()
    {
        var response = await Client.GetAsync("/legacy/app/books/7");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("wandered off the shelf", await response.Content.ReadAsStringAsync());
    }
}
