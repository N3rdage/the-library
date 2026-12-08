using System.Net;
using BookTracker.Web.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;

namespace BookTracker.Tests.Api;

// The real root mapping behind a TestServer, over a web root in a temp folder
// that stands in for wwwroot with (or without) Vite's output in app/.
[Trait("Category", TestCategories.Unit)]
public sealed class VueAppHostingTests : IDisposable
{
    private const string IndexHtml = "<!doctype html><title>Bookcase</title>";
    private const string RetiredWorker = "self.registration.unregister();";

    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), $"vue-app-{Guid.NewGuid():N}");

    public VueAppHostingTests()
    {
        Directory.CreateDirectory(_webRoot);
        WriteFile(VueAppHosting.RetiredServiceWorkerFile, RetiredWorker);
    }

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
        WriteFile("app/icons/icon.svg", "<svg/>");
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
        app.UseVueApp();
        app.MapGet("/api/ping", () => "api");
        app.MapGet("/books", () => "blazor");
        await app.StartAsync();
        return app;
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/books")]
    [InlineData("/books/7")]
    [InlineData("/add?isbn=9780141036144")]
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

        var response = await app.GetTestClient().GetAsync("/assets/index-abc123.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("console.log('bookcase');", await response.Content.ReadAsStringAsync());
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
    }

    [Theory]
    [InlineData("/sw.js", "self.addEventListener('install', () => {});")]
    [InlineData("/manifest.webmanifest", "{\"name\":\"Bookcase\"}")]
    [InlineData("/index.html", IndexHtml)]
    [InlineData("/icons/icon.svg", "<svg/>")]
    public async Task TheServiceWorker_manifest_icons_andIndex_areServedAsFiles_withNoCache(string url, string content)
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(content, await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Theory]
    [InlineData("/assets/index-gone.js")]
    [InlineData("/_framework/blazor.web.js")]
    public async Task AMissingFile_isA404_notIndexHtml(string url)
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual(IndexHtml, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api/ping", HttpStatusCode.OK)]
    [InlineData("/api/nope", HttpStatusCode.NotFound)]
    [InlineData("/openapi/v1.json", HttpStatusCode.NotFound)]
    [InlineData("/warmup", HttpStatusCode.NotFound)]
    [InlineData("/.auth/me", HttpStatusCode.NotFound)]
    public async Task TheServerPaths_areNeverIndexHtml(string url, HttpStatusCode status)
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        Assert.Equal(status, response.StatusCode);
        Assert.NotEqual(IndexHtml, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/app", "/")]
    [InlineData("/app/", "/")]
    [InlineData("/app/books?x=1", "/books?x=1")]
    [InlineData("/app/books/7?tab=copies", "/books/7?tab=copies")]
    [InlineData("/app/assets/index-abc123.js", "/assets/index-abc123.js")]
    [InlineData("/app//evil.example/x", "/evil.example/x")]
    [InlineData("/app///evil.example/x?y=1", "/evil.example/x?y=1")]
    [InlineData("/app/%5Cevil.example", "/evil.example")]
    [InlineData("/app/%5C%5Cevil.example", "/evil.example")]
    [InlineData("/app/%2F%2Fevil.example", "/%2F%2Fevil.example")]
    public async Task AnOldAppAddress_is302dToTheRoot(string url, string location)
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync(url);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal(location, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task TheOldAppServiceWorker_isTheRetiredOne()
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/app/sw.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(RetiredWorker, await response.Content.ReadAsStringAsync());
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task APathThatOnlyStartsLikeApp_isAClientRoute()
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().GetAsync("/appendix");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(IndexHtml, await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/books/7")]
    [InlineData("/index.html")]
    public async Task WithNoBuiltApp_everyVueAddressIsA404(string url)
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

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/books/7")).StatusCode);

        WriteBuiltApp();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/books/7")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/assets/index-abc123.js")).StatusCode);

        File.Delete(Path.Combine(_webRoot, "app", "assets", "index-abc123.js"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/assets/index-abc123.js")).StatusCode);
    }

    [Fact]
    public async Task APostToAClientRoute_isNotAnsweredWithIndexHtml()
    {
        WriteBuiltApp();
        await using var app = await StartAsync();

        var response = await app.GetTestClient().PostAsync("/books/7", new StringContent(""));

        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }
}
