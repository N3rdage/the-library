using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Endpoints;

namespace BookTracker.Tests.Components;

// App.razor passes the request's CSP nonce to <ImportMap />, which renders an
// inline script the CSP would otherwise block. App itself needs the full
// router and static-asset pipeline, so this renders ImportMap the way App does.
[Trait("Category", TestCategories.Component)]
public sealed class ImportMapNonceTests : ComponentTestBase
{
    [Fact]
    public void TheImportMapScript_carriesTheNonce()
    {
        var cut = Render<ImportMap>(p => p.AddUnmatched("nonce", "abc123=="));

        var script = cut.Find("script[type=importmap]");
        Assert.Equal("abc123==", script.GetAttribute("nonce"));
    }
}
