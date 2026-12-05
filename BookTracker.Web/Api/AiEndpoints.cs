using BookTracker.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace BookTracker.Web.Api;

// Which AI providers this deployment can call, for the provider pickers.
public static class AiEndpoints
{
    public static IEndpointRouteBuilder MapAiEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/ai/providers", ListProviders)
            .WithName("ListAiProviders")
            .Produces<AiProvidersResponse>();
        return app;
    }

    internal static IResult ListProviders([FromServices] AIProviderFactory factory)
    {
        var available = factory.AvailableProviders;
        AIProvider? defaultProvider = available.Contains(factory.ActiveProvider)
            ? factory.ActiveProvider
            : available.Count > 0 ? available[0] : null;
        return Results.Ok(new AiProvidersResponse(available, defaultProvider));
    }
}

/// <summary><see cref="DefaultProvider"/> is the configured one when it is available,
/// else the first available, else null when none is.</summary>
public sealed record AiProvidersResponse(IReadOnlyList<AIProvider> Providers, AIProvider? DefaultProvider);
