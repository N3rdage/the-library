using BookTracker.Application;
using BookTracker.Web.Components.Shared;
using BookTracker.Web.Services;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudBlazor;
using NSubstitute;

namespace BookTracker.Tests.Components;

// The provider picker and calls chip, and the note shown instead when no
// provider is configured.
[Trait("Category", TestCategories.Component)]
public class AIProviderToggleTests : ComponentTestBase
{
    private void AddFactory(AIOptions options)
    {
        var factory = new AIProviderFactory(Substitute.For<IDispatcher>(), Options.Create(options), NullLoggerFactory.Instance);
        factory.Initialize();
        Services.AddSingleton(factory);
    }

    [Fact]
    public void WithNoProvider_saysSo_andShowsNoPickerOrCallsChip()
    {
        AddFactory(new AIOptions());

        var cut = Render<AIProviderToggle>();

        Assert.Contains("No AI provider configured", cut.Markup);
        Assert.DoesNotContain("calls", cut.Markup);
        Assert.Empty(cut.FindComponents<MudSelect<AIProvider>>());
    }

    [Fact]
    public void WithAProvider_showsThePickerAndCallsChip()
    {
        AddFactory(new AIOptions { Anthropic = new AnthropicOptions { ApiKey = "key" } });

        var cut = Render<AIProviderToggle>();

        Assert.DoesNotContain("No AI provider configured", cut.Markup);
        Assert.Single(cut.FindComponents<MudSelect<AIProvider>>());
        Assert.Contains("0 calls", cut.Markup);
    }
}
