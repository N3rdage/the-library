using System.Text.RegularExpressions;

namespace BookTracker.Tests.Security;

// The root service worker caches same-origin GETs, so signed-in paths must
// pass through it untouched or their responses outlive the session.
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

    private static string Script() => File.ReadAllText(Path.Combine(RepoRoot(), "BookTracker.Web", "wwwroot", "service-worker.js"));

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
