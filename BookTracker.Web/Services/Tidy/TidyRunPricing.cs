using BookTracker.Application.Ai;
using Microsoft.Extensions.Options;

namespace BookTracker.Web.Services.Tidy;

/// <summary>What a tidy-up run can count of its spend, from AI:Prices and the
/// default provider's models, shared by the /tidy page and the API. A run with
/// a dollar limit is refused before it starts when a model the default provider
/// uses has no price, since its spend could not be counted; a run without one
/// needs no prices.</summary>
public sealed class TidyRunPricing(IOptions<AIOptions> options)
{
    /// <summary>The configured prices, as the run history and the runner use
    /// them.</summary>
    public IReadOnlyDictionary<string, AiModelPrice> Prices => options.Value.Prices;

    /// <summary>The models the default provider uses (Anthropic's fast and
    /// deep models, Microsoft Foundry's fast and deep deployments, or the Azure
    /// OpenAI deployment; blank names left out) that have no price, matched as
    /// <see cref="AiUsageCost.IsPriced"/> matches.</summary>
    public IReadOnlyList<string> UnpricedModels()
    {
        var ai = options.Value;
        string[] models = ai.DefaultProvider switch
        {
            AIProvider.Anthropic => [ai.Anthropic.FastModel, ai.Anthropic.DeepModel],
            AIProvider.MicrosoftFoundry => [ai.MicrosoftFoundry.FastDeployment, ai.MicrosoftFoundry.DeepDeployment],
            AIProvider.AzureOpenAI => [ai.AzureOpenAI.Deployment],
            _ => [],
        };
        return models
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(m => !AiUsageCost.IsPriced(ai.Prices, m))
            .ToList();
    }

    /// <summary>Why a run with a dollar limit cannot start, or null when every
    /// model the default provider uses has a price.</summary>
    public string? DollarLimitRefusal()
    {
        var unpriced = UnpricedModels();
        return unpriced.Count == 0
            ? null
            : $"No price in AI:Prices for {string.Join(", ", unpriced)}, so a dollar limit cannot be kept. Leave the dollar limit blank to run to the book limit.";
    }
}
