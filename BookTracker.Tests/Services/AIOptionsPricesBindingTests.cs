using BookTracker.Application.Ai;
using BookTracker.Web.Services;
using Microsoft.Extensions.Configuration;

namespace BookTracker.Tests;

// AI:Prices binds from configuration into AIOptions.Prices: one positional
// AiModelPrice record per model key, merged onto the default list prices (a
// configured model replaces its default, the other defaults stay), and the
// dictionary keeps its case-insensitive key comparer through binding.
[Trait("Category", TestCategories.Unit)]
public class AIOptionsPricesBindingTests
{
    private static AIOptions Bind(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(s => new KeyValuePair<string, string?>(s.Key, s.Value)))
            .Build();
        var options = new AIOptions();
        configuration.GetSection(AIOptions.SectionName).Bind(options);
        return options;
    }

    [Fact]
    public void Prices_bindPerModel_asPositionalRecords_overridingADefault_andAddingAModel()
    {
        var options = Bind(
            ("AI:Prices:Claude-Sonnet-4-6:InputPerMillion", "4"),
            ("AI:Prices:Claude-Sonnet-4-6:OutputPerMillion", "20"),
            ("AI:Prices:books-gpt:InputPerMillion", "1"),
            ("AI:Prices:books-gpt:OutputPerMillion", "2"));

        Assert.Equal(4, options.Prices.Count);
        Assert.Equal(new AiModelPrice(4m, 20m), options.Prices["claude-sonnet-4-6"]);
        Assert.Equal(new AiModelPrice(1m, 2m), options.Prices["books-gpt"]);
        Assert.Equal(new AiModelPrice(5.00m, 25.00m), options.Prices["claude-opus-4-6"]);
        Assert.Equal(new AiModelPrice(2.50m, 10.00m), options.Prices["gpt-4o"]);
        Assert.Same(StringComparer.OrdinalIgnoreCase, options.Prices.Comparer);
    }

    [Fact]
    public void Prices_keysStayCaseInsensitive_afterBinding()
    {
        var options = Bind(
            ("AI:Prices:gpt-4o:InputPerMillion", "2.50"),
            ("AI:Prices:gpt-4o:OutputPerMillion", "10.00"));

        Assert.True(options.Prices.ContainsKey("GPT-4O"));
    }

    [Fact]
    public void NoPricesSection_leavesTheDefaultListPrices()
    {
        var prices = Bind(("AI:DefaultProvider", "Anthropic")).Prices;

        Assert.Equal(3, prices.Count);
        Assert.Equal(new AiModelPrice(3.00m, 15.00m), prices["claude-sonnet-4-6"]);
        Assert.Equal(new AiModelPrice(5.00m, 25.00m), prices["claude-opus-4-6"]);
        Assert.Equal(new AiModelPrice(2.50m, 10.00m), prices["GPT-4o"]);
    }
}
