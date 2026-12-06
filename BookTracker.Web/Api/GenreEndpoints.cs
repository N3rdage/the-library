using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Genres;

namespace BookTracker.Web.Api;

// Genre administration for the Vue front end: the flat genre list (the page
// builds the tree) and the add, rename, merge and delete writes of
// GenreListViewModel. Each handler dispatches the existing Application query or
// command, whose rules (blank or taken name, circular hierarchy, genre in use)
// stay there. A success is a 200 with the command's message; a refusal is a 409
// carrying its text, and a genre being renamed, merged or deleted that no longer
// exists is a 404. An add under a parent that has gone is a refusal, a 409.
public static class GenreEndpoints
{
    public static IEndpointRouteBuilder MapGenreEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/genres", ListAsync)
            .WithName("GetGenres")
            .Produces<IReadOnlyList<GenreListItem>>();
        app.MapPost("/genres", AddAsync)
            .Accepts<AddGenreRequest>("application/json")
            .WithName("AddGenre")
            .Produces<GenreMessageResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPut("/genres/{id:int}/name", RenameAsync)
            .Accepts<RenameGenreRequest>("application/json")
            .WithName("RenameGenre")
            .Produces<GenreMessageResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/genres/{id:int}/merge", MergeAsync)
            .Accepts<MergeGenreRequest>("application/json")
            .WithName("MergeGenre")
            .Produces<GenreMessageResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapDelete("/genres/{id:int}", DeleteAsync)
            .WithName("DeleteGenre")
            .Produces<GenreMessageResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    internal static async Task<IResult> ListAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetGenreList(), ct));

    internal static async Task<IResult> AddAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AddGenreRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        return ToResult(await dispatcher.Send(new AddGenre(request.Name ?? "", request.ParentGenreId), ct));
    }

    internal static async Task<IResult> RenameAsync(int id, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<RenameGenreRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        return ToResult(await dispatcher.Send(new RenameGenre(id, request.Name ?? ""), ct));
    }

    internal static async Task<IResult> MergeAsync(int id, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<MergeGenreRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        return ToResult(await dispatcher.Send(new MergeGenre(id, request.TargetGenreId), ct));
    }

    internal static async Task<IResult> DeleteAsync(int id, IDispatcher dispatcher, CancellationToken ct) =>
        ToResult(await dispatcher.Send(new DeleteGenre(id), ct));

    // The command reports a missing genre by its shared message, so that is the
    // one refusal told apart from the rest.
    private static IResult ToResult(GenreAdminResult result)
    {
        if (result.Success)
            return Results.Ok(new GenreMessageResponse(result.SuccessMessage ?? ""));

        var status = result.ErrorMessage == GenreAdminResult.NotFound.ErrorMessage
            ? StatusCodes.Status404NotFound
            : StatusCodes.Status409Conflict;
        return Results.Problem(
            statusCode: status,
            title: status == StatusCodes.Status404NotFound ? "Not found" : "Conflict",
            detail: result.ErrorMessage);
    }
}

public sealed record GenreMessageResponse(string Message);

public sealed record AddGenreRequest([property: JsonRequired] string? Name, int? ParentGenreId);

public sealed record RenameGenreRequest([property: JsonRequired] string? Name);

public sealed record MergeGenreRequest([property: JsonRequired] int TargetGenreId);
