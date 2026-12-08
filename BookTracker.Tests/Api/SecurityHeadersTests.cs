using System.Net;
using BookTracker.Web.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;

namespace BookTracker.Tests.Api;

[Trait("Category", TestCategories.Unit)]
public sealed class SecurityHeadersTests : IDisposable
{
    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), $"security-headers-{Guid.NewGuid():N}");

    public SecurityHeadersTests()
    {
        Directory.CreateDirectory(Path.Combine(_webRoot, "app"));
        File.WriteAllText(Path.Combine(_webRoot, "app", "index.html"), "<!doctype html>");
    }

    public void Dispose() => Directory.Delete(_webRoot, recursive: true);

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = _webRoot,
            WebRootPath = _webRoot,
        });
        builder.WebHost.UseTestServer();

        var app = builder.Build();
        app.UsePathBase(LegacyAppHosting.BasePath);
        app.UseRouting();
        app.UseSecurityHeaders();
        app.UseVueApp();
        app.MapGet("/", () => "blazor");
        app.MapGet("/nonce", (HttpContext context) => context.GetCspNonce());
        app.MapGet("/api/ping", () => "api");
        await app.StartAsync();
        return app;
    }

    private static string Csp(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues("Content-Security-Policy"));

    private static string Directive(string policy, string name) =>
        Assert.Single(policy.Split(';').Select(d => d.Trim()), d => d.StartsWith(name + " ", StringComparison.Ordinal));

    [Fact]
    public async Task ABlazorResponse_carriesTheCspAsOneHeader()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/legacy/");

        var policy = Csp(response);
        Assert.Contains("default-src 'self'", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.Contains("object-src 'none'", policy);
    }

    [Fact]
    public async Task TheScriptSrc_hasANonce_andNoUnsafeKeywords()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/legacy/");

        var scriptSrc = Directive(Csp(response), "script-src");
        Assert.Matches(@"^script-src 'self' 'nonce-[A-Za-z0-9+/]{22}=='$", scriptSrc);
        Assert.DoesNotContain("unsafe-inline", scriptSrc);
        Assert.DoesNotContain("unsafe-eval", scriptSrc);
    }

    [Fact]
    public async Task TwoRequests_getTwoDifferentNonces()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        var first = Directive(Csp(await client.GetAsync("/legacy/")), "script-src");
        var second = Directive(Csp(await client.GetAsync("/legacy/")), "script-src");

        Assert.NotEqual(first, second);
    }

    [Fact]
    public async Task TheNonceInTheHeader_isTheOneOnTheHttpContext()
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/legacy/nonce");

        var nonce = await response.Content.ReadAsStringAsync();
        Assert.Contains($"'nonce-{nonce}'", Directive(Csp(response), "script-src"));
    }

    [Theory]
    [InlineData("/", HttpStatusCode.OK)]
    [InlineData("/books/7", HttpStatusCode.OK)]
    [InlineData("/assets/index-gone.js", HttpStatusCode.NotFound)]
    [InlineData("/api/ping", HttpStatusCode.OK)]
    [InlineData("/api/nope", HttpStatusCode.NotFound)]
    public async Task OutsideLegacy_theVueAppsPolicyApplies_exactly(string url, HttpStatusCode status)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(VueAppHosting.ContentSecurityPolicy, Csp(response));
    }

    [Fact]
    public void TheVueAppsPolicy_hasNoUnsafeScriptSources_andForbidsFramingAndOtherOrigins()
    {
        var policy = VueAppHosting.ContentSecurityPolicy;

        Assert.Equal("script-src 'self'", Directive(policy, "script-src"));
        Assert.Contains("default-src 'self'", policy);
        Assert.Contains("connect-src 'self'", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.Contains("object-src 'none'", policy);
        Assert.DoesNotContain("unsafe-eval", policy);
    }

    [Theory]
    [InlineData("/legacy/")]
    [InlineData("/legacy/app/")]
    public async Task UnderTheLegacyPathBase_theNonceCspApplies_evenWhereThePathLooksLikeTheVueApp(string url)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        Assert.Matches(@"^script-src 'self' 'nonce-[A-Za-z0-9+/]{22}=='$", Directive(Csp(response), "script-src"));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/api/ping")]
    [InlineData("/legacy/")]
    public async Task TheOtherSecurityHeaders_applyEverywhere(string url)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("strict-origin-when-cross-origin", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("camera=(self), microphone=(), geolocation=(), payment=()", Assert.Single(response.Headers.GetValues("Permissions-Policy")));
    }
}
