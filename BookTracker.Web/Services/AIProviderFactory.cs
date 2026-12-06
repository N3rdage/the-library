using BookTracker.Application;
using Microsoft.Extensions.Options;

namespace BookTracker.Web.Services;

/// <summary>
/// Manages AI provider selection and creates the active service instance.
/// Scoped lifetime — one per Blazor circuit. Allows runtime provider switching.
/// </summary>
public class AIProviderFactory(
    IDispatcher dispatcher,
    IOptions<AIOptions> options,
    ILoggerFactory loggerFactory)
{
    private readonly AIOptions _options = options.Value;
    private AIProvider _activeProvider;
    private IAIAssistantService? _currentService;

    public AIProvider ActiveProvider => _activeProvider;
    public IReadOnlyList<AIProvider> AvailableProviders => GetAvailableProviders();

    /// <summary>The configured default when it is available, else the first
    /// available provider, else null when none is configured.</summary>
    public AIProvider? DefaultProvider
    {
        get
        {
            var available = AvailableProviders;
            if (available.Contains(_options.DefaultProvider)) return _options.DefaultProvider;
            return available.Count > 0 ? available[0] : null;
        }
    }

    public void Initialize()
    {
        _activeProvider = DefaultProvider ?? _options.DefaultProvider;
    }

    /// <summary>The service for the active provider, created on first use and
    /// after each <see cref="SwitchProvider"/>. Virtual so a ViewModel test can
    /// stand in a substituted <see cref="IAIAssistantService"/>.</summary>
    public virtual IAIAssistantService GetService()
    {
        if (_currentService is null || GetProviderForService(_currentService) != _activeProvider)
        {
            _currentService = CreateService(_activeProvider);
        }
        return _currentService;
    }

    public void SwitchProvider(AIProvider provider)
    {
        if (_activeProvider == provider) return;
        _activeProvider = provider;
        _currentService = null; // force recreation on next GetService()
    }

    private IAIAssistantService CreateService(AIProvider provider) => provider switch
    {
        AIProvider.Anthropic => new AnthropicAIAssistantService(dispatcher, _options.Anthropic, loggerFactory.CreateLogger<AnthropicAIAssistantService>()),
        AIProvider.MicrosoftFoundry => new MicrosoftFoundryAIAssistantService(dispatcher, _options.MicrosoftFoundry, loggerFactory.CreateLogger<MicrosoftFoundryAIAssistantService>()),
        AIProvider.AzureOpenAI => new AzureOpenAIAssistantService(dispatcher, _options.AzureOpenAI, loggerFactory.CreateLogger<AzureOpenAIAssistantService>()),
        _ => throw new ArgumentOutOfRangeException(nameof(provider))
    };

    private List<AIProvider> GetAvailableProviders()
    {
        var providers = new List<AIProvider>();
        if (!string.IsNullOrEmpty(_options.Anthropic.ApiKey))
            providers.Add(AIProvider.Anthropic);
        if (!string.IsNullOrEmpty(_options.MicrosoftFoundry.ApiKey) && !string.IsNullOrEmpty(_options.MicrosoftFoundry.Endpoint))
            providers.Add(AIProvider.MicrosoftFoundry);
        if (!string.IsNullOrEmpty(_options.AzureOpenAI.ApiKey) && !string.IsNullOrEmpty(_options.AzureOpenAI.Endpoint))
            providers.Add(AIProvider.AzureOpenAI);
        return providers;
    }

    private static AIProvider? GetProviderForService(IAIAssistantService service) => service switch
    {
        AnthropicAIAssistantService => AIProvider.Anthropic,
        MicrosoftFoundryAIAssistantService => AIProvider.MicrosoftFoundry,
        AzureOpenAIAssistantService => AIProvider.AzureOpenAI,
        _ => null
    };
}
