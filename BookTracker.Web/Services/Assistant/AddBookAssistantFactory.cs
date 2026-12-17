using BookTracker.Application;
using BookTracker.Web.Services.Covers;
using Microsoft.Extensions.Options;

namespace BookTracker.Web.Services.Assistant;

/// <summary>Hands out the Add book assistant when its provider is configured. Only
/// Anthropic carries one, so without an Anthropic key there is none.</summary>
public class AddBookAssistantFactory(
    IDispatcher dispatcher,
    IBookLookupService lookup,
    ICoverImageDownloader downloader,
    IOptions<AIOptions> options,
    ILoggerFactory loggerFactory)
{
    public virtual IAddBookAssistant? Create() =>
        string.IsNullOrEmpty(options.Value.Anthropic.ApiKey)
            ? null
            : new AnthropicAddBookAssistant(dispatcher, lookup, downloader, options.Value.Anthropic, loggerFactory.CreateLogger<AnthropicAddBookAssistant>());
}
