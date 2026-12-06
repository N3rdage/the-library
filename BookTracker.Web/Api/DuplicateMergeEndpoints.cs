using BookTracker.Application;
using BookTracker.Application.Authors;
using BookTracker.Application.Books;
using BookTracker.Application.Works;

namespace BookTracker.Web.Api;

// The author, work and edition merge pages for the Vue front end, mirroring
// AuthorMergeViewModel, WorkMergeViewModel and EditionMergeViewModel. A preview
// answers the Application load result as is (a side that is gone comes back
// null, and a pair that cannot merge carries its incompatibility reason). A
// merge handler reports a refusal as an unsuccessful result rather than by
// throwing, so a result with Success false becomes a 409 problem carrying its
// message; ids that cannot name two different rows are a 400 validation problem.
public static class DuplicateMergeEndpoints
{
    public static IEndpointRouteBuilder MapDuplicateMergeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/duplicates/authors/merge-preview", PreviewAuthorsAsync)
            .WithName("GetAuthorMergePreview")
            .Produces<AuthorMergeLoadResult>()
            .ProducesValidationProblem();
        app.MapPost("/duplicates/authors/merge", MergeAuthorsAsync)
            .Accepts<MergeRequest>("application/json")
            .WithName("MergeDuplicateAuthors")
            .Produces<AuthorMergeResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapGet("/duplicates/works/merge-preview", PreviewWorksAsync)
            .WithName("GetWorkMergePreview")
            .Produces<WorkMergeLoadResult>()
            .ProducesValidationProblem();
        app.MapPost("/duplicates/works/merge", MergeWorksAsync)
            .Accepts<MergeRequest>("application/json")
            .WithName("MergeDuplicateWorks")
            .Produces<WorkMergeResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapGet("/duplicates/editions/merge-preview", PreviewEditionsAsync)
            .WithName("GetEditionMergePreview")
            .Produces<EditionMergeLoadResult>()
            .ProducesValidationProblem();
        app.MapPost("/duplicates/editions/merge", MergeEditionsAsync)
            .Accepts<MergeRequest>("application/json")
            .WithName("MergeDuplicateEditions")
            .Produces<EditionMergeResult>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    internal static async Task<IResult> PreviewAuthorsAsync(int idA, int idB, IDispatcher dispatcher, CancellationToken ct) =>
        CheckPair("idA", idA, "idB", idB) ?? Results.Ok(await dispatcher.Query(new GetAuthorMergePreview(idA, idB), ct));

    internal static async Task<IResult> PreviewWorksAsync(int idA, int idB, IDispatcher dispatcher, CancellationToken ct) =>
        CheckPair("idA", idA, "idB", idB) ?? Results.Ok(await dispatcher.Query(new GetWorkMergePreview(idA, idB), ct));

    internal static async Task<IResult> PreviewEditionsAsync(int idA, int idB, IDispatcher dispatcher, CancellationToken ct) =>
        CheckPair("idA", idA, "idB", idB) ?? Results.Ok(await dispatcher.Query(new GetEditionMergePreview(idA, idB), ct));

    internal static async Task<IResult> MergeAuthorsAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ReadAsync(context, ct);
        if (problem is not null) return problem;
        var result = await dispatcher.Send(new MergeAuthors(request!.WinnerId, request.LoserId), ct);
        return result.Success ? Results.Ok(result) : Refused(result.ErrorMessage);
    }

    internal static async Task<IResult> MergeWorksAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ReadAsync(context, ct);
        if (problem is not null) return problem;
        var result = await dispatcher.Send(new MergeWorks(request!.WinnerId, request.LoserId), ct);
        return result.Success ? Results.Ok(result) : Refused(result.ErrorMessage);
    }

    internal static async Task<IResult> MergeEditionsAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ReadAsync(context, ct);
        if (problem is not null) return problem;
        var result = await dispatcher.Send(new MergeEditions(request!.WinnerId, request.LoserId), ct);
        return result.Success ? Results.Ok(result) : Refused(result.ErrorMessage);
    }

    private static async Task<(MergeRequest? Request, IResult? Problem)> ReadAsync(HttpContext context, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<MergeRequest>(context, ct);
        if (problem is not null) return (null, problem);
        if (request is null)
            return (null, ApiProblemDetails.Invalid("body", "A request body is required."));
        var invalid = CheckPair("winnerId", request.WinnerId, "loserId", request.LoserId);
        return invalid is null ? (request, null) : (null, invalid);
    }

    private static IResult? CheckPair(string firstField, int first, string secondField, int second)
    {
        if (first <= 0)
            return ApiProblemDetails.Invalid(firstField, "An id is required.");
        if (second <= 0)
            return ApiProblemDetails.Invalid(secondField, "An id is required.");
        if (first == second)
            return ApiProblemDetails.Invalid(secondField, "A merge needs two different ids.");
        return null;
    }

    private static IResult Refused(string? message) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict", detail: message);
}

public sealed record MergeRequest(int WinnerId, int LoserId);
