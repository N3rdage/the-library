using BookTracker.Application;
using BookTracker.Application.Ai;
using BookTracker.Application.Books;
using BookTracker.Application.Series;
using BookTracker.Application.Works;
using BookTracker.Data;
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
    private const int MaxSeriesNameLength = 300;
    internal const int MaxGenreNames = 20;
    internal const int MaxReasoningLength = 4000;
    internal const int MaxBookTitles = 200;

    // The routes that call an AI provider (these four and the recon flagging
    // route in ReconEndpoints) share one window of their own, so
    // a stuck page or a repeated click cannot run up the provider bill, and an AI
    // loop cannot use up the online-lookup window that ISBN lookups need. Like
    // that one, it guards against a client loop, not an attacker: Bookcase has a
    // single owner, and AiUsage records what each call cost.
    public const string RateLimitPolicy = "ai-calls";
    public const int PermitLimit = 20;
    public static readonly TimeSpan RateLimitWindow = TimeSpan.FromMinutes(1);

    public static IEndpointRouteBuilder MapAiEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/ai/providers", ListProviders)
            .WithName("ListAiProviders")
            .Produces<AiProvidersResponse>();
        app.MapGet("/ai/usage", GetUsageAsync)
            .WithName("GetAiUsage")
            .Produces<AiUsageResponse>();
        app.MapPost("/ai/advice", AssessBookAsync)
            .RequireRateLimiting(RateLimitPolicy)
            .Accepts<BookAdviceRequest>("application/json")
            .WithName("AssessBookWithAi")
            .Produces<BookAdvisorResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        app.MapPost("/ai/shopping-suggestions", SuggestShoppingListAsync)
            .RequireRateLimiting(RateLimitPolicy)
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
        app.MapGet("/ai/genre-cleanup", ListBooksNeedingGenresAsync)
            .WithName("ListBooksNeedingGenres")
            .Produces<GenreCleanupResponse>();
        app.MapPost("/ai/genre-cleanup/{bookId:int}/suggestion", SuggestGenresAsync)
            .RequireRateLimiting(RateLimitPolicy)
            .WithName("SuggestGenresForBook")
            .Produces<GenreSuggestionResult>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        app.MapPost("/ai/genre-cleanup/{bookId:int}/genres", AddGenresAsync)
            .Accepts<AddGenresRequest>("application/json")
            .WithName("AddGenresToBook")
            .Produces<AddGenresResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesValidationProblem();
        app.MapPost("/ai/collection-suggestions", SuggestCollectionsAsync)
            .RequireRateLimiting(RateLimitPolicy)
            .WithName("SuggestCollections")
            .Produces<CollectionSuggestionResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        app.MapPost("/ai/collection-suggestions/series", CreateSeriesFromSuggestionAsync)
            .Accepts<CreateSeriesFromSuggestionRequest>("application/json")
            .WithName("CreateSeriesFromCollectionSuggestion")
            .Produces<CreateSeriesFromSuggestionResponse>()
            .ProducesValidationProblem();
        return app;
    }

    internal static IResult ListProviders([FromServices] AIProviderFactory factory)
    {
        return Results.Ok(new AiProvidersResponse(factory.AvailableProviders, factory.DefaultProvider));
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
        [FromServices] ILoggerFactory loggerFactory,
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

        return await CallAiAsync(aiFactory, provider, Log(loggerFactory), service => service.AssessBookAsync(query, ct));
    }

    internal static Task<IResult> SuggestShoppingListAsync(
        [FromServices] AIProviderFactory aiFactory,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken ct,
        [FromQuery] AIProvider? provider = null) =>
        CallAiAsync(aiFactory, provider, Log(loggerFactory), service => service.SuggestShoppingListAsync(ct));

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

    // The 50 books with the fewest genres, as the Blazor cleanup card lists them.
    internal static async Task<IResult> ListBooksNeedingGenresAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(new GenreCleanupResponse(await dispatcher.Query(new GetBooksNeedingGenres(), ct)));

    // The inputs are the book's row in that list, as the Blazor card sends them, so
    // a book outside the list is a 404.
    internal static async Task<IResult> SuggestGenresAsync(
        int bookId,
        IDispatcher dispatcher,
        [FromServices] AIProviderFactory aiFactory,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken ct,
        [FromQuery] AIProvider? provider = null)
    {
        var rows = await dispatcher.Query(new GetBooksNeedingGenres(), ct);
        var book = rows.FirstOrDefault(b => b.Id == bookId);
        if (book is null)
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found",
                detail: "That book is not in the genre cleanup list.");

        return await CallAiAsync(aiFactory, provider, Log(loggerFactory), service =>
            service.SuggestGenresAsync(book.Title, book.Author, book.Subtitle, book.CurrentGenres, ct));
    }

    internal static async Task<IResult> AddGenresAsync(
        int bookId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AddGenresRequest>(context, ct);
        if (problem is not null) return problem;
        var names = request?.Genres?
            .Select(g => g?.Trim() ?? string.Empty)
            .Where(g => g.Length > 0)
            .Distinct()
            .ToList();
        if (names is null or [])
            return ApiProblemDetails.Invalid("genres", "Name at least one genre.");
        if (names.Count > MaxGenreNames)
            return ApiProblemDetails.Invalid("genres", $"Use at most {MaxGenreNames} genres.");
        if (names.Any(g => g.Length > Genre.NameMaxLength))
            return ApiProblemDetails.Invalid("genres", $"Use at most {Genre.NameMaxLength} characters per genre.");

        var genres = await dispatcher.Send(new AddGenresToWork(bookId, names), ct);
        return genres is null
            ? Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found",
                detail: "That book was not found.")
            : Results.Ok(new AddGenresResponse(genres));
    }

    internal static Task<IResult> SuggestCollectionsAsync(
        [FromServices] AIProviderFactory aiFactory,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken ct,
        [FromQuery] AIProvider? provider = null) =>
        CallAiAsync(aiFactory, provider, Log(loggerFactory), service => service.SuggestCollectionsAsync(ct));

    // A type other than "Series" makes a Collection, as the Blazor page does. A blank
    // or clashing name is a 400 here rather than the 409 other endpoints give a rule.
    internal static async Task<IResult> CreateSeriesFromSuggestionAsync(
        HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<CreateSeriesFromSuggestionRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        var name = request.Name?.Trim();
        if (string.IsNullOrEmpty(name))
            return ApiProblemDetails.Invalid("name", "Series name is required.");
        if (ApiProblemDetails.FirstTooLong(
                ("name", name, MaxSeriesNameLength),
                ("reasoning", request.Reasoning, MaxReasoningLength)) is { } tooLong)
            return tooLong;
        var titles = request.BookTitles ?? [];
        if (titles.Count > MaxBookTitles)
            return ApiProblemDetails.Invalid("bookTitles", $"Use at most {MaxBookTitles} titles.");
        if (titles.Any(t => t is null || t.Length > MaxTitleLength))
            return ApiProblemDetails.Invalid("bookTitles", $"Each title must be text of at most {MaxTitleLength} characters.");

        var type = string.Equals(request.Type, nameof(SeriesType.Series), StringComparison.OrdinalIgnoreCase)
            ? SeriesType.Series
            : SeriesType.Collection;
        try
        {
            var id = await dispatcher.Send(new CreateSeriesFromSuggestion(name, type, request.Reasoning, titles), ct);
            return id is int created
                ? Results.Ok(new CreateSeriesFromSuggestionResponse(created))
                : ApiProblemDetails.Invalid("name", $"A series named “{name}” already exists.");
        }
        catch (DomainRuleException ex)
        {
            return ApiProblemDetails.Invalid("name", ex.Message);
        }
    }

    internal static ILogger Log(ILoggerFactory loggerFactory) =>
        loggerFactory.CreateLogger("BookTracker.Web.Api.AiEndpoints");

    // No provider is a 503, an unavailable chosen one a 400, and a failing call
    // a 502 with a fixed detail: the provider's exception text (which can carry
    // SDK or request details) goes to the log, never to the client.
    internal static async Task<IResult> CallAiAsync<T>(
        AIProviderFactory aiFactory, AIProvider? provider, ILogger logger, Func<IAIAssistantService, Task<T>> call)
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
            logger.LogWarning(ex, "AI request failed");
            return Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "AI request failed",
                detail: "The AI provider could not answer; try again.");
        }
    }
}

public sealed record BookAdviceRequest(string? Query);

public sealed record AddRecommendationRequest(string? Title, string? Author);

public sealed record AddRecommendationResponse(bool Added);

/// <summary>The books with the fewest genres, each with its current genre names.</summary>
public sealed record GenreCleanupResponse(IReadOnlyList<BookGenreRow> Books);

public sealed record AddGenresRequest(IReadOnlyList<string>? Genres);

/// <summary>The book's genre names after the change.</summary>
public sealed record AddGenresResponse(IReadOnlyList<string> Genres);

/// <summary>A grouping the AI suggested; <see cref="Type"/> is "Series", or anything
/// else for a Collection.</summary>
public sealed record CreateSeriesFromSuggestionRequest(
    string? Name, string? Type, string? Reasoning, IReadOnlyList<string>? BookTitles);

public sealed record CreateSeriesFromSuggestionResponse(int Id);

/// <summary>This month's usage by provider and model; the client words the line.</summary>
public sealed record AiUsageResponse(IReadOnlyList<AiUsageLine> Lines);

/// <summary><see cref="DefaultProvider"/> is the configured one when it is available,
/// else the first available, else null when none is.</summary>
public sealed record AiProvidersResponse(IReadOnlyList<AIProvider> Providers, AIProvider? DefaultProvider);
