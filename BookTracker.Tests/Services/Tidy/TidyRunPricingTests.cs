using BookTracker.Application.Ai;
using BookTracker.Web.Services;
using BookTracker.Web.Services.Tidy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace BookTracker.Tests.Services.Tidy;

// The default prices on AIOptions, how AI:Prices binds onto them, and the
// models a dollar-limited tidy-up run needs priced: those of the default
// provider.
[Trait("Category", TestCategories.Unit)]
public class TidyRunPricingTests
{
    private static TidyRunPricing Pricing(AIOptions options) => new(Options.Create(options));

    [Fact]
    public void DefaultPrices_coverTheDefaultModels_caseInsensitively()
    {
        var prices = new AIOptions().Prices;

        Assert.Equal(new AiModelPrice(3.00m, 15.00m), prices["claude-sonnet-4-6"]);
        Assert.Equal(new AiModelPrice(5.00m, 25.00m), prices["claude-opus-4-6"]);
        Assert.Equal(new AiModelPrice(2.50m, 10.00m), prices["GPT-4o"]);
    }

    [Fact]
    public void ConfiguredPrices_overrideADefault_addModels_andKeepTheOtherDefaults()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AI:Prices:Claude-Sonnet-4-6:InputPerMillion"] = "4",
                ["AI:Prices:Claude-Sonnet-4-6:OutputPerMillion"] = "20",
                ["AI:Prices:books-gpt:InputPerMillion"] = "1",
                ["AI:Prices:books-gpt:OutputPerMillion"] = "2",
            })
            .Build();
        var options = new AIOptions();

        configuration.GetSection(AIOptions.SectionName).Bind(options);

        Assert.Equal(new AiModelPrice(4m, 20m), options.Prices["claude-sonnet-4-6"]);
        Assert.Equal(new AiModelPrice(1m, 2m), options.Prices["BOOKS-GPT"]);
        Assert.Equal(new AiModelPrice(5.00m, 25.00m), options.Prices["claude-opus-4-6"]);
        Assert.Equal(new AiModelPrice(2.50m, 10.00m), options.Prices["gpt-4o"]);
        Assert.Equal(4, options.Prices.Count);
        Assert.Same(StringComparer.OrdinalIgnoreCase, options.Prices.Comparer);
    }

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
