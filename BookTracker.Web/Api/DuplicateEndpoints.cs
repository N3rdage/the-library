using BookTracker.Application;
using BookTracker.Application.Duplicates;
using BookTracker.Data.Models;

namespace BookTracker.Web.Api;

// The Duplicates page for the Vue front end, mirroring DuplicatesViewModel's
// LoadAsync, DismissAsync and UnignoreAsync. The report is the Application
// read model as is. The two writes are idempotent in the Application layer
// (a dismissal that exists, or a restore of one that is gone, changes
// nothing), so they answer 204 either way; a request that cannot name a pair
// is a 400 validation problem.
public static class DuplicateEndpoints
{
    internal const int NoteMaxLength = 1000; // IgnoredDuplicate.Note's column length

    public static IEndpointRouteBuilder MapDuplicateEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/duplicates", GetReportAsync)
            .WithName("GetDuplicateReport")
            .Produces<DuplicateReport>();
        app.MapPost("/duplicates/dismissals", DismissAsync)
            .Accepts<DismissDuplicateRequest>("application/json")
            .WithName("DismissDuplicatePair")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem();
        app.MapDelete("/duplicates/dismissals/{id:int}", RestoreAsync)
            .WithName("RestoreDismissedDuplicate")
            .Produces(StatusCodes.Status204NoContent);
        return app;
    }

    // Orphaned dismissals are swept first, as the page's load does.
    internal static async Task<IResult> GetReportAsync(IDispatcher dispatcher, CancellationToken ct)
    {
        await dispatcher.Send(new SweepOrphanedDismissals(), ct);
        return Results.Ok(await dispatcher.Query(new GetDuplicateReport(), ct));
    }

    // The type is its name (Author, Work, Book or Edition, any case); a number
    // or a comma list is not accepted. Equal or non-positive ids are a 400.
    internal static async Task<IResult> DismissAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<DismissDuplicateRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        var text = request.Type?.Trim();
        if (string.IsNullOrEmpty(text)
            || text.All(char.IsDigit)
            || text.Contains(',')
            || !Enum.TryParse<DuplicateEntityType>(text, ignoreCase: true, out var type)
            || !Enum.IsDefined(type))
            return ApiProblemDetails.Invalid("type", "Use Author, Work, Book or Edition.");
        if (request.IdA <= 0)
            return ApiProblemDetails.Invalid("idA", "An id is required.");
        if (request.IdB <= 0)
            return ApiProblemDetails.Invalid("idB", "An id is required.");
        if (request.IdA == request.IdB)
            return ApiProblemDetails.Invalid("idB", "A pair needs two different ids.");

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (ApiProblemDetails.TooLong("note", note, NoteMaxLength) is { } tooLong)
            return tooLong;

        await dispatcher.Send(new DismissDuplicatePair(type, request.IdA, request.IdB, note), ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> RestoreAsync(int id, IDispatcher dispatcher, CancellationToken ct)
    {
        await dispatcher.Send(new RestoreDismissedDuplicate(id), ct);
        return Results.NoContent();
    }
}

public sealed record DismissDuplicateRequest(string? Type, int IdA, int IdB, string? Note);
