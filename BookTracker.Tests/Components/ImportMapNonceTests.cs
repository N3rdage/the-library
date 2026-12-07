using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Endpoints;

namespace BookTracker.Tests.Components;

// App.razor passes the request's CSP nonce to <ImportMap />, which renders an
// inline script the CSP would otherwise block. App itself needs the full
// router and static-asset pipeline, so this renders ImportMap the way App does,
// with a definition standing in for the one MapStaticAssets puts on the endpoint.
[Trait("Category", TestCategories.Component)]
public sealed class ImportMapNonceTests : ComponentTestBase
{
    [Fact]
    public void TheImportMapScript_carriesTheNonce()
    {
        var definition = new ImportMapDefinition(
            new Dictionary<string, string> { ["app"] = "/app.js" }, scopes: null, integrity: null);

        var cut = Render<ImportMap>(p => p
            .Add(x => x.ImportMapDefinition, definition)
            .AddUnmatched("nonce", "abc123=="));

        var script = cut.Find("script[type=importmap]");
        Assert.Equal("abc123==", script.GetAttribute("nonce"));
    }
}
