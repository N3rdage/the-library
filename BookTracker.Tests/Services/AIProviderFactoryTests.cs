using BookTracker.Application;
using BookTracker.Web.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace BookTracker.Tests.Services;

// The one rule for the default provider: the configured default when it is
// available, else the first available, else none.
[Trait("Category", TestCategories.Unit)]
public class AIProviderFactoryTests
{
    private static AIProviderFactory Create(AIProvider configuredDefault, bool anthropic, bool azure)
    {
        var options = new AIOptions { DefaultProvider = configuredDefault };
        if (anthropic) options.Anthropic = new AnthropicOptions { ApiKey = "key" };
        if (azure) options.AzureOpenAI = new AzureOpenAIOptions { Endpoint = "https://example.invalid/", ApiKey = "key", Deployment = "gpt" };
        return new AIProviderFactory(Substitute.For<IDispatcher>(), Options.Create(options), NullLoggerFactory.Instance);
    }

    [Fact]
    public void DefaultProvider_isTheConfiguredOne_whenItIsAvailable()
    {
        var factory = Create(AIProvider.AzureOpenAI, anthropic: true, azure: true);

        Assert.Equal(AIProvider.AzureOpenAI, factory.DefaultProvider);
    }

    [Fact]
    public void DefaultProvider_isTheFirstAvailable_whenTheConfiguredOneIsNot()
    {
        var factory = Create(AIProvider.Anthropic, anthropic: false, azure: true);

        Assert.Equal(AIProvider.AzureOpenAI, factory.DefaultProvider);
    }

    [Fact]
    public void DefaultProvider_isNull_whenNoneIsConfigured()
    {
        var factory = Create(AIProvider.Anthropic, anthropic: false, azure: false);

        Assert.Null(factory.DefaultProvider);
    }

    [Fact]
    public void Initialize_activatesTheDefaultProvider_whenOneIsAvailable()
    {
        var factory = Create(AIProvider.Anthropic, anthropic: false, azure: true);

        factory.Initialize();

        Assert.Equal(AIProvider.AzureOpenAI, factory.ActiveProvider);
    }

    [Fact]
    public void Initialize_keepsTheConfiguredDefault_whenNoneIsAvailable()
    {
        var factory = Create(AIProvider.AzureOpenAI, anthropic: false, azure: false);

        factory.Initialize();

        Assert.Equal(AIProvider.AzureOpenAI, factory.ActiveProvider);
    }
}
