using BookTracker.Web;
using Microsoft.AspNetCore.Routing;

namespace BookTracker.Tests.E2E;

// The browser tests drive interactive pages, which need _framework/blazor.web.js to start a
// circuit. That script is served only through MapStaticAssets, so this checks, without a
// browser, a database or a started server, that the host built from the browser tests'
// command line maps it and can read the file. Without either argument in PlaywrightFixture.HostArgs every
// interactive browser test waits for a circuit that never comes (backlog #663).
[Trait("Category", TestCategories.Unit)]
public class BrowserTestHostTests
{
    [Fact]
    public async Task BrowserTestHost_ServesTheBlazorScript()
    {
        await using var app = ProgramSetup.Build(PlaywrightFixture.HostArgs);

        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText);

        Assert.Contains("_framework/blazor.web.js", routes);
        Assert.True(app.Environment.WebRootFileProvider.GetFileInfo("_framework/blazor.web.js").Exists,
            "The host maps the Blazor script but cannot read the file.");
    }
}
