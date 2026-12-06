using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy;
using Microsoft.Extensions.Options;

namespace BookTracker.Tests.Services.Tidy;

// The models a dollar-limited tidy-up run needs priced: those of the default
// provider, checked against AIOptions.Prices (whose defaults and binding
// AIOptionsPricesBindingTests covers).
[Trait("Category", TestCategories.Unit)]
public class TidyRunPricingTests
{
    private static TidyRunPricing Pricing(AIOptions options) => new(Options.Create(options));

    [Fact]
    public void Anthropic_withDefaultModels_needsNothing()
    {
        var pricing = Pricing(new AIOptions());

        Assert.Empty(pricing.UnpricedModels());
        Assert.Null(pricing.DollarLimitRefusal());
    }

    [Fact]
    public void Anthropic_namesItsUnpricedFastAndDeepModels()
    {
        var options = new AIOptions();
        options.Anthropic.FastModel = "claude-fast-x";
        options.Anthropic.DeepModel = "claude-deep-x";

        var pricing = Pricing(options);

        Assert.Equal(["claude-fast-x", "claude-deep-x"], pricing.UnpricedModels());
        Assert.Equal(
            "No price in AI:Prices for claude-fast-x, claude-deep-x, so a dollar limit cannot be kept. Leave the dollar limit blank to run to the book limit.",
            pricing.DollarLimitRefusal());
    }

    [Fact]
    public void MicrosoftFoundry_checksBothDeployments_andIgnoresABlankOne()
    {
        var options = new AIOptions { DefaultProvider = AIProvider.MicrosoftFoundry };
        options.MicrosoftFoundry.FastDeployment = "foundry-sonnet";
        options.MicrosoftFoundry.DeepDeployment = " ";
        options.Prices["foundry-sonnet"] = new(3m, 15m);

        Assert.Empty(Pricing(options).UnpricedModels());

        options.MicrosoftFoundry.DeepDeployment = "foundry-opus";
        Assert.Equal(["foundry-opus"], Pricing(options).UnpricedModels());
    }

    [Fact]
    public void AzureOpenAI_checksItsDeployment()
    {
        var options = new AIOptions { DefaultProvider = AIProvider.AzureOpenAI };
        options.AzureOpenAI.Deployment = "books-gpt";

        Assert.Equal(["books-gpt"], Pricing(options).UnpricedModels());

        options.AzureOpenAI.Deployment = "GPT-4O";
        Assert.Empty(Pricing(options).UnpricedModels());
    }
}
