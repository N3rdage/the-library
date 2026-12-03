using BookTracker.Web.Components.Layout;
using Bunit;
using Microsoft.AspNetCore.Components;

namespace BookTracker.Tests.Components;

// Keyboard and screen-reader structure of the shell: a skip link first in the
// tab order that lands on the one main landmark, plus a labelled nav.
[Trait("Category", TestCategories.Component)]
public class MainLayoutLandmarkTests : ComponentTestBase
{
    private static readonly RenderFragment Body = builder => builder.AddMarkupContent(0, "<p>body</p>");

    [Fact]
    public void SkipLink_isTheFirstFocusableElement_andTargetsTheMainContent()
    {
        var cut = Render<MainLayout>(p => p.Add(l => l.Body, Body));

        var first = cut.Find("a[href], button, input, select, textarea, [tabindex]:not([tabindex='-1'])");

        Assert.Equal("Skip to main content", first.TextContent.Trim());
        Assert.Equal("#main-content", first.GetAttribute("href"));
        var target = cut.Find("#main-content");
        Assert.Equal("MAIN", target.TagName);
        Assert.Equal("-1", target.GetAttribute("tabindex"));
    }

    [Fact]
    public void Layout_hasOneMain_aHeader_aLabelledNav_andAFooter()
    {
        var cut = Render<MainLayout>(p => p.Add(l => l.Body, Body));

        Assert.Single(cut.FindAll("main"));
        Assert.Single(cut.FindAll("header"));
        Assert.Single(cut.FindAll("footer"));
        Assert.Equal("Main", cut.Find("header nav").GetAttribute("aria-label"));
    }

    [Fact]
    public void Nav_linksToTheVueAddPage_withAFullPageLoad()
    {
        var cut = Render<MainLayout>(p => p.Add(l => l.Body, Body));

        var link = cut.Find("header nav a[href='/app/add']");

        Assert.Equal("_top", link.GetAttribute("target"));
    }

    [Fact]
    public void Nav_linksToTheVueBookshopPage_withAFullPageLoad()
    {
        var cut = Render<MainLayout>(p => p.Add(l => l.Body, Body));

        var link = cut.Find("header nav a[href='/app/bookshop']");

        Assert.Equal("_top", link.GetAttribute("target"));
    }
}
