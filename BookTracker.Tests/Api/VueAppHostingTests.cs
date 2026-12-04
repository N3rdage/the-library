using System.Net;
using BookTracker.Web.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;

namespace BookTracker.Tests.Api;

// The real /app/ mapping behind a TestServer, over a web root in a temp folder
// that stands in for wwwroot with (or without) Vite's output in app/.
[Trait("Category", TestCategories.Unit)]
public sealed class VueAppHostingTests : IDisposable
{
    private const string IndexHtml = "<!doctype html><title>Bookcase</title>";

    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), $"vue-app-{Guid.NewGuid():N}");

    public VueAppHostingTests() => Directory.CreateDirectory(_webRoot);

    public void Dispose() => Directory.Delete(_webRoot, recursive: true);

    private void WriteFile(string relativePath, string content)
    {
        var path = Path.Combine(_webRoot, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private void WriteBuiltApp()
    {
        WriteFile("app/index.html", IndexHtml);
        WriteFile("app/assets/index-abc123.js", "console.log('bookcase');");
        WriteFile("app/sw.js", "self.addEventListener('install', () => {});");
        WriteFile("app/manifest.webmanifest", "{\"name\":\"Bookcase\"}");
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = _webRoot,
            WebRootPath = _webRoot,
        });
        builder.WebHost.UseTestServer();

        var app = builder.Build();
        app.MapVueApp();
        app.MapGet("/", () => "blazor");
        await app.StartAsync();
        return app;
    }

    private static string ScriptSrc(HttpResponseMessage response)
    {
        var policy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        return Assert.Single(policy.Split(';').Select(d => d.Trim()), d => d.StartsWith("script-src ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("/app/")]
    [InlineData("/app/books/7")]
    [InlineData("/app/books/add?isbn=9780141036144")]
    public async Task AClientRoute_servesIndexHtml_withNoCache(string url)
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(IndexHtml, await response.Content.ReadAsStringAsync());
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task AHashedAsset_isServedAsTheFile_andCachedForGood()
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/app/assets/index-abc123.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("console.log('bookcase');", await response.Content.ReadAsStringAsync());
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/app/sw.js", "self.addEventListener('install', () => {});")]
    [InlineData("/app/manifest.webmanifest", "{\"name\":\"Bookcase\"}")]
    [InlineData("/app/index.html", IndexHtml)]
    public async Task TheServiceWorker_manifest_andIndex_areServedAsFiles_withNoCache(string url, string content)
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(content, await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task AMissingFile_isA404_notIndexHtml()
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/app/assets/index-gone.js");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual(IndexHtml, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/app/")]
    [InlineData("/app/books/7")]
    [InlineData("/app/assets/index-abc123.js")]
    [InlineData("/app/assets/index-gone.js")]
    public async Task EveryResponseUnderApp_carriesTheCsp_withNoUnsafeScriptSources(string url)
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        var scriptSrc = ScriptSrc(response);
        Assert.Equal("script-src 'self'", scriptSrc);
        Assert.DoesNotContain("unsafe-inline", scriptSrc);
        Assert.DoesNotContain("unsafe-eval", scriptSrc);
    }

    [Fact]
    public async Task ThePolicy_forbidsFramingAndOtherOriginsForScriptsAndConnections()
    {
        Assert.Contains("default-src 'self'", VueAppHosting.ContentSecurityPolicy);
        Assert.Contains("connect-src 'self'", VueAppHosting.ContentSecurityPolicy);
        Assert.Contains("frame-ancestors 'none'", VueAppHosting.ContentSecurityPolicy);
        Assert.Contains("object-src 'none'", VueAppHosting.ContentSecurityPolicy);
        Assert.DoesNotContain("unsafe-eval", VueAppHosting.ContentSecurityPolicy);

        WriteBuiltApp();
        await using var app = await StartAsync();
        var response = await app.GetTestClient().GetAsync("/app/");

        Assert.Equal(VueAppHosting.ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public async Task ThePathsOutsideApp_getNoCspHeader()
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/");

        Assert.Equal("blazor", await response.Content.ReadAsStringAsync());
        Assert.False(response.Headers.Contains("Content-Security-Policy"));
    }

    [Theory]
    [InlineData("/app/")]
    [InlineData("/app/books/7")]
    [InlineData("/app/index.html")]
    public async Task WithNoBuiltApp_everythingUnderAppIsA404(string url)
    {
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AFileBuiltAfterStartup_isServed_andADeletedOneIsNot()
    {
        await using var app = await StartAsync();
        var client = app.GetTestClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/app/books/7")).StatusCode);

        WriteBuiltApp();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/app/books/7")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/app/assets/index-abc123.js")).StatusCode);

        File.Delete(Path.Combine(_webRoot, "app", "assets", "index-abc123.js"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/app/assets/index-abc123.js")).StatusCode);
    }

    [Fact]
    public async Task APostToAClientRoute_isNotAnsweredWithIndexHtml()
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().PostAsync("/app/books/7", new StringContent(""));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }
}
