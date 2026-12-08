using System.Text.RegularExpressions;

namespace BookTracker.Tests.Security;

// The Blazor app's service worker (scope /legacy/) caches same-origin GETs,
// so signed-in paths must pass through it untouched or their responses
// outlive the session. The root /service-worker.js is the retired worker.
[Trait("Category", TestCategories.Unit)]
public class ServiceWorkerCacheScopeTests
{
    [Fact]
    public void PassThroughListCoversSignedInPaths()
    {
        var match = Regex.Match(Script(), @"const PASS_THROUGH_PREFIXES = \[(?<items>[^\]]*)\];");

        Assert.True(match.Success, "PASS_THROUGH_PREFIXES array literal not found in service-worker.js.");
        var prefixes = Regex.Matches(match.Groups["items"].Value, @"'([^']*)'").Select(m => m.Groups[1].Value);
        Assert.Equal(new[] { "/.auth/", "/app/", "/api/" }.Order(), prefixes.Order());
    }

    [Fact]
    public void CatalogSnapshotIsHandledBeforeThePassThrough()
    {
        var script = Script();
        var handler = script[script.IndexOf("addEventListener('fetch'", StringComparison.Ordinal)..];

        var snapshot = handler.IndexOf("'/api/catalog-snapshot'", StringComparison.Ordinal);
        var passThrough = handler.IndexOf("PASS_THROUGH_PREFIXES", StringComparison.Ordinal);

        Assert.True(snapshot >= 0, "The catalog-snapshot branch is missing from the fetch handler.");
        Assert.True(passThrough >= 0, "The fetch handler does not use PASS_THROUGH_PREFIXES.");
        Assert.True(snapshot < passThrough, "The catalog-snapshot branch must come before the pass-through check.");
    }

    [Fact]
    public void AssetCacheVersionIsPastTheOneThatStoredSignedInResponses()
    {
        Assert.DoesNotContain("const CACHE_VERSION = 'booktracker-v3';", Script());
    }

    [Fact]
    public void TheAppPathsResolveAgainstTheWorkersScope()
    {
        var script = Script();

        Assert.Contains("const SCOPE_PATH = new URL(self.registration.scope).pathname;", script);
        Assert.Contains("url.pathname.startsWith(BLAZOR_HUB_PATH)", script);
        Assert.Contains("url.pathname.startsWith(BOOKSHOP_PATH)", script);
        Assert.DoesNotContain("'/_blazor'", script);
        Assert.DoesNotContain("'/bookshop'", script);
    }

    [Fact]
    public void TheRetiredRootWorker_keepsTheCatalogCache_unregisters_andReloadsItsWindows()
    {
        var script = File.ReadAllText(WebRootFile("retired-service-worker.js"));

        Assert.Contains("self.skipWaiting()", script);
        Assert.Contains("const CATALOG_CACHE = 'booktracker-catalog-v1';", script);
        Assert.Contains("keys.filter(k => k !== CATALOG_CACHE).map(k => caches.delete(k))", script);
        Assert.Contains("self.registration.unregister()", script);
        Assert.Contains("client.navigate(client.url)", script);
        Assert.Contains("const CATALOG_CACHE = 'booktracker-catalog-v1';", Script());
    }

    private static string Script() => File.ReadAllText(WebRootFile("service-worker.js"));

    private static string WebRootFile(string name) => Path.Combine(RepoRoot(), "BookTracker.Web", "wwwroot", name);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "BookTracker.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("BookTracker.slnx not found above the test output directory.");
    }
}
