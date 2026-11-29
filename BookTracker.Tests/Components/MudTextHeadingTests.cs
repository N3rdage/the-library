using Bunit;
using MudBlazor;

namespace BookTracker.Tests.Components;

/// <summary>
/// The heading scanner in <c>RazorHeadings</c> assumes MudText renders the
/// element its Typo names and that HtmlTag overrides it; this renders the
/// real component to hold that assumption.
/// </summary>
[Trait("Category", TestCategories.Component)]
public class MudTextHeadingTests : ComponentTestBase
{
    [Theory]
    [InlineData(Typo.h1, "H1")]
    [InlineData(Typo.h4, "H4")]
    [InlineData(Typo.h6, "H6")]
    public void TypoHeadingRendersItsOwnElement(Typo typo, string element)
    {
        var cut = Render<MudText>(p => p.Add(x => x.Typo, typo).AddChildContent("Title"));

        Assert.Equal(element, cut.Find(".mud-typography").TagName);
    }

    [Fact]
    public void HtmlTagOverridesTheElementButKeepsTheStyle()
    {
        var cut = Render<MudText>(p => p.Add(x => x.Typo, Typo.h6).Add(x => x.HtmlTag, "h2").AddChildContent("Title"));

        var element = cut.Find(".mud-typography");
        Assert.Equal("H2", element.TagName);
        Assert.Contains("mud-typography-h6", element.ClassName);
    }
}
