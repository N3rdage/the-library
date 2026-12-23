using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data.Models;
using BookTracker.Web.Services;
using Microsoft.AspNetCore.Mvc;

namespace BookTracker.Web.Api;

// The collection recon list for the Vue front end: books flagged as possible
// collections (Suspected) or collections nobody has checked (NotVerified), by
// title, with the count of each. The optional state filter is Suspected or
// NotVerified by name (any case), never a number; anything else is a 400.
// Drew answers each book through PUT /books/{id}/collection-state.
// POST /recon/collections/flag asks the AI about the next batch of candidate
// books (by id after the optional afterId) and flags the ones it says are
// probably collections as Suspected; the caller repeats with lastBookId while
// hasMore. It only flags: it never names or counts a book's works.
public static class ReconEndpoints
{
    internal const int FlagBatchSize = 50;

    public static IEndpointRouteBuilder MapReconEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/recon/collections", GetCollectionsAsync)
            .WithName("GetCollectionRecon")
            .Produces<CollectionReconResult>()
            .ProducesValidationProblem();
        app.MapPost("/recon/collections/flag", FlagProbableCollectionsAsync)
            .RequireRateLimiting(AiEndpoints.RateLimitPolicy)
            .Accepts<FlagCollectionsRequest>("application/json")
            .WithName("FlagProbableCollections")
            .Produces<FlagCollectionsResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return app;
    }

    internal static async Task<IResult> GetCollectionsAsync(
        string? state, IDispatcher dispatcher, CancellationToken ct)
    {
        BookCollectionState? filter = null;
        if (!string.IsNullOrWhiteSpace(state))
        {
            var text = state.Trim();
            if (text.All(char.IsDigit) || text.Contains(',')
                || !Enum.TryParse<BookCollectionState>(text, ignoreCase: true, out var parsed)
                || !GetCollectionRecon.IsReconState(parsed))
                return ApiProblemDetails.Invalid("state", "Use Suspected or NotVerified.");
            filter = parsed;
        }

        return Results.Ok(await dispatcher.Query(new GetCollectionRecon(filter), ct));
    }

    internal static async Task<IResult> FlagProbableCollectionsAsync(
        HttpContext context,
        IDispatcher dispatcher,
        [FromServices] AIProviderFactory aiFactory,
        [FromServices] ILoggerFactory loggerFactory,
        CancellationToken ct,
        [FromQuery] AIProvider? provider = null)
    {
        FlagCollectionsRequest? request = null;
        if (context.Request.ContentLength != 0 && context.Request.ContentType is not null)
        {
            var (body, problem) = await ApiProblemDetails.ReadBodyAsync<FlagCollectionsRequest>(context, ct);
            if (problem is not null) return problem;
            request = body;
        }

        var page = await dispatcher.Query(new GetCollectionFlagCandidates(request?.AfterId, FlagBatchSize), ct);
        if (page.Books.Count == 0)
            return Results.Ok(new FlagCollectionsResponse(0, 0, null, false));

        IReadOnlyList<int>? probable = null;
        var answer = await AiEndpoints.CallAiAsync(aiFactory, provider, AiEndpoints.Log(loggerFactory), async service =>
        {
            probable = await service.FindProbableCollectionsAsync(page.Books, ct);
            return probable ?? throw new InvalidOperationException("The AI answer was unusable.");
        });
        if (probable is null) return answer;

        var flagged = probable.Count == 0
            ? 0
            : await dispatcher.Send(new FlagSuspectedCollections(probable), ct);
        return Results.Ok(new FlagCollectionsResponse(page.Books.Count, flagged, page.Books[^1].Id, page.HasMore));
    }
}

public sealed record FlagCollectionsRequest(int? AfterId);

public sealed record FlagCollectionsResponse(int CheckedCount, int FlaggedCount, int? LastBookId, bool HasMore);
