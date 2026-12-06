using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Duplicates;

namespace BookTracker.Web.Api;

// The book-pair outcomes of the Duplicates page for the Vue front end,
// mirroring DuplicatesViewModel.ResolveBookPairAsync and BookPairActions. The
// outcome descriptions come from the Application layer's one wording, for both
// books as survivor, so the page can switch outcome or survivor without another
// request. A resolve answers the Application result; a refused step is a 409
// problem carrying its message, a book that is gone a 404, and ids or a
// survivor that cannot name a pair a 400 validation problem.
public static class DuplicateBookPairEndpoints
{
    public static IEndpointRouteBuilder MapDuplicateBookPairEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/duplicates/books/outcomes", GetOutcomesAsync)
            .WithName("GetBookPairOutcomes")
            .Produces<BookPairOutcomes>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPost("/duplicates/books/resolve", ResolveAsync)
            .Accepts<ResolveBookPairRequest>("application/json")
            .WithName("ResolveDuplicateBookPair")
            .Produces<BookPairResolution>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    internal static async Task<IResult> GetOutcomesAsync(int idA, int idB, IDispatcher dispatcher, CancellationToken ct) =>
        CheckPair(idA, idB) ?? Results.Ok(await dispatcher.Query(new GetBookPairOutcomes(idA, idB), ct));

    internal static async Task<IResult> ResolveAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<ResolveBookPairRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (CheckPair(request.IdA, request.IdB) is { } invalid)
            return invalid;
        if (!Enum.IsDefined(request.Outcome))
            return ApiProblemDetails.Invalid("outcome", "Use CapturedTwice, SameBookTwoCopies, DifferentEditions or NotSameBook.");
        if (request.SurvivorId != request.IdA && request.SurvivorId != request.IdB)
            return ApiProblemDetails.Invalid("survivorId", "The survivor must be one of the pair.");

        var result = await dispatcher.Send(new ResolveBookPair(request.IdA, request.IdB, request.Outcome, request.SurvivorId), ct);
        return result.Success
            ? Results.Ok(result)
            : Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict", detail: result.ErrorMessage);
    }

    private static IResult? CheckPair(int idA, int idB)
    {
        if (idA <= 0)
            return ApiProblemDetails.Invalid("idA", "An id is required.");
        if (idB <= 0)
            return ApiProblemDetails.Invalid("idB", "An id is required.");
        if (idA == idB)
            return ApiProblemDetails.Invalid("idB", "A pair needs two different ids.");
        return null;
    }
}

public sealed record ResolveBookPairRequest(
    [property: JsonRequired] int IdA,
    [property: JsonRequired] int IdB,
    [property: JsonRequired] BookPairOutcome Outcome,
    [property: JsonRequired] int SurvivorId);
