using System.Text.Json;

namespace BookTracker.Tests.Architecture;

/// <summary>
/// Bookcase publishes framework-dependent, so the App Service stack supplies the runtime. The
/// net10.0 build must be able to start on an 11.0-only runtime, which needs <c>rollForward</c>
/// in the generated runtime config (Tests references Web, so the file is copied beside the tests).
/// </summary>
[Trait("Category", TestCategories.Unit)]
public class RollForwardTests
{
    [Fact]
    public void WebRuntimeConfigRollsForwardToTheNextMajor()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "BookTracker.Web.runtimeconfig.json");
        Assert.True(File.Exists(path), "Expected BookTracker.Web.runtimeconfig.json beside the test assembly.");

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var rollForward = doc.RootElement.GetProperty("runtimeOptions").GetProperty("rollForward").GetString();

        Assert.Equal("Major", rollForward);
    }
}
