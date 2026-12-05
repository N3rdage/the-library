using BookTracker.Application;
using BookTracker.Application.Ai;
using BookTracker.Application.Wishlist;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BookTracker.Web.Api;

// What the AI assistant page needs: the providers this deployment can call, this
// month's usage, the book advisor and the shopping suggestions.
public static class AiEndpoints
{
    internal const int MaxAdviceQueryLength = 500;
    private const int MaxTitleLength = 300;
    private const int MaxAuthorLength = 200;

    public static IEndpointRouteBuilder MapAiEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/ai/providers", ListProviders)
            .WithName("ListAiProviders")
            .Produces<AiProvidersResponse>();
        app.MapGet("/ai/usage", GetUsageAsync)
            .WithName("GetAiUsage")
            .Produces<AiUsageResponse>();
        app.MapPost("/ai/advice", AssessBookAsync)
            .Accepts<BookAdviceRequest>("application/json")
            .WithName("AssessBookWithAi")
            .Produces<BookAdvisorResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        app.MapPost("/ai/shopping-suggestions", SuggestShoppingListAsync)
            .WithName("SuggestShoppingList")
            .Produces<ShoppingSuggestionResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        app.MapPost("/ai/shopping-suggestions/wishlist", AddRecommendationToWishlistAsync)
            .Accepts<AddRecommendationRequest>("application/json")
            .WithName("AddRecommendationToWishlist")
            .Produces<AddRecommendationResponse>()
            .ProducesValidationProblem();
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

    internal static async Task<IResult> GetUsageAsync(
        IDispatcher dispatcher, IOptions<AIOptions> aiOptions, CancellationToken ct)
    {
        var summary = await dispatcher.Query(new GetAiUsageSummary(aiOptions.Value.Prices), ct);
        return Results.Ok(new AiUsageResponse(summary.ThisMonth));
    }

    internal static async Task<IResult> AssessBookAsync(
        HttpContext context,
        [FromServices] AIProviderFactory aiFactory,
        CancellationToken ct,
        [FromQuery] AIProvider? provider = null)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<BookAdviceRequest>(context, ct);
        if (problem is not null) return problem;
        var query = request?.Query?.Trim();
        if (string.IsNullOrEmpty(query))
            return ApiProblemDetails.Invalid("query", "Describe the book to assess.");
        if (query.Length > MaxAdviceQueryLength)
            return ApiProblemDetails.Invalid("query", $"Use at most {MaxAdviceQueryLength} characters.");

        return await CallAiAsync(aiFactory, provider, service => service.AssessBookAsync(query, ct));
    }

    internal static Task<IResult> SuggestShoppingListAsync(
        [FromServices] AIProviderFactory aiFactory,
        CancellationToken ct,
        [FromQuery] AIProvider? provider = null) =>
        CallAiAsync(aiFactory, provider, service => service.SuggestShoppingListAsync(ct));

    // A recommendation already on the wishlist (same title and author) is not added twice.
    internal static async Task<IResult> AddRecommendationToWishlistAsync(
        HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AddRecommendationRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (string.IsNullOrWhiteSpace(request.Title))
            return ApiProblemDetails.Invalid("title", "A title is required.");
        if (ApiProblemDetails.FirstTooLong(
                ("title", request.Title, MaxTitleLength),
                ("author", request.Author, MaxAuthorLength)) is { } tooLong)
            return tooLong;

        var author = request.Author ?? string.Empty;
        if (await dispatcher.Query(new GetWishlistItemExists(request.Title, author), ct))
            return Results.Ok(new AddRecommendationResponse(false));

        await dispatcher.Send(new AddWishlistItem(
            request.Title, author, WishlistPriority.Medium, Isbns: [], CoverUrl: null), ct);
        return Results.Ok(new AddRecommendationResponse(true));
    }

    // No provider is a 503, an unavailable chosen one a 400, and a failing call
    // a 502 worded like the Blazor page's error.
    private static async Task<IResult> CallAiAsync<T>(
        AIProviderFactory aiFactory, AIProvider? provider, Func<IAIAssistantService, Task<T>> call)
    {
        if (aiFactory.AvailableProviders.Count == 0)
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "AI is not available",
                detail: "No AI provider is configured.");
        if (LookupEndpoints.UseProvider(aiFactory, provider) is { } providerProblem) return providerProblem;

        try
        {
            return Results.Ok(await call(aiFactory.GetService()));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "AI request failed",
                detail: "AI request failed: " + ex.Message);
        }
    }
}

public sealed record BookAdviceRequest(string? Query);

public sealed record AddRecommendationRequest(string? Title, string? Author);

public sealed record AddRecommendationResponse(bool Added);

/// <summary>This month's usage by provider and model; the client words the line.</summary>
public sealed record AiUsageResponse(IReadOnlyList<AiUsageLine> Lines);

/// <summary><see cref="DefaultProvider"/> is the configured one when it is available,
/// else the first available, else null when none is.</summary>
public sealed record AiProvidersResponse(IReadOnlyList<AIProvider> Providers, AIProvider? DefaultProvider);
