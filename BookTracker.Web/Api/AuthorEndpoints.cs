using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Authors;

namespace BookTracker.Web.Api;

// Author administration for the Vue front end: the author list and an author's
// detail (what AuthorListViewModel and AuthorDetailViewModel read), and the
// rename, alias, promote and delete writes of AuthorDetailViewModel and the
// list page. Each handler dispatches the existing Application query or command.
// The commands answer a missing row, or a write with nothing to change, with a
// silent no-op result; here a missing author (or alias target) is a 404 and any
// other no-op a 409, and a refusal carrying a message is a 409 with that text.
public static class AuthorEndpoints
{
    internal const int NameMaxLength = 200; // Author.Name's column length

    public static IEndpointRouteBuilder MapAuthorEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/authors", GetListAsync)
            .WithName("GetAuthors")
            .Produces<IReadOnlyList<AuthorRow>>();
        app.MapGet("/authors/{id:int}", GetDetailAsync)
            .WithName("GetAuthorDetail")
            .Produces<AuthorDetailResult>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPut("/authors/{id:int}/name", RenameAsync)
            .Accepts<RenameAuthorRequest>("application/json")
            .WithName("RenameAuthor")
            .Produces<AuthorMessageResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/authors/{id:int}/alias-of", MarkAliasOfAsync)
            .Accepts<MarkAliasOfRequest>("application/json")
            .WithName("MarkAuthorAsAliasOf")
            .Produces<AuthorMessageResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/authors/{id:int}/promote", PromoteAsync)
            .WithName("PromoteAuthorToCanonical")
            .Produces<AuthorMessageResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapDelete("/authors/{id:int}", DeleteAsync)
            .WithName("DeleteAuthor")
            .Produces<AuthorMessageResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    internal static async Task<IResult> GetListAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetAuthorList(), ct));

    internal static async Task<IResult> GetDetailAsync(int id, IDispatcher dispatcher, CancellationToken ct)
    {
        var detail = await dispatcher.Query(new GetAuthorDetail(id), ct);
        return detail is null ? NotFound(id) : Results.Ok(detail);
    }

    // A blank name is a 400, as is one past the column length.
    internal static async Task<IResult> RenameAsync(int id, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<RenameAuthorRequest>(context, ct);
        if (problem is not null) return problem;
        var name = request?.Name?.Trim();
        if (string.IsNullOrEmpty(name))
            return ApiProblemDetails.Invalid("name", "A name is required.");
        if (ApiProblemDetails.TooLong("name", name, NameMaxLength) is { } tooLong)
            return tooLong;

        return await ToResultAsync(await dispatcher.Send(new RenameAuthor(id, name), ct), id, null, dispatcher, ct);
    }

    internal static async Task<IResult> MarkAliasOfAsync(int id, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<MarkAliasOfRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (request.CanonicalAuthorId == id)
            return ApiProblemDetails.Invalid("canonicalAuthorId", "An author cannot be an alias of itself.");

        return await ToResultAsync(
            await dispatcher.Send(new MarkAuthorAsAliasOf(id, request.CanonicalAuthorId), ct),
            id, request.CanonicalAuthorId, dispatcher, ct);
    }

    internal static async Task<IResult> PromoteAsync(int id, IDispatcher dispatcher, CancellationToken ct) =>
        await ToResultAsync(await dispatcher.Send(new PromoteAuthorToCanonical(id), ct), id, null, dispatcher, ct);

    internal static async Task<IResult> DeleteAsync(int id, IDispatcher dispatcher, CancellationToken ct) =>
        await ToResultAsync(await dispatcher.Send(new DeleteAuthor(id), ct), id, null, dispatcher, ct);

    // Success is a 200 with the message; a refusal is a 409 carrying its text.
    // A silent no-op is a 404 when the author (or the alias target) is gone,
    // otherwise a 409 saying nothing changed.
    private static async Task<IResult> ToResultAsync(
        AuthorAdminResult result, int id, int? otherId, IDispatcher dispatcher, CancellationToken ct)
    {
        if (result.Success)
            return Results.Ok(new AuthorMessageResponse(result.SuccessMessage ?? ""));
        if (result.ErrorMessage is { } error)
            return Conflict(error);

        if (await dispatcher.Query(new GetAuthorDetail(id), ct) is null) return NotFound(id);
        if (otherId is { } other && await dispatcher.Query(new GetAuthorDetail(other), ct) is null) return NotFound(other);
        return Conflict("Nothing to change.");
    }

    private static IResult NotFound(int id) =>
        Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: $"Author {id} not found.");

    private static IResult Conflict(string detail) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict", detail: detail);
}

public sealed record AuthorMessageResponse(string Message);

public sealed record RenameAuthorRequest(string? Name);

public sealed record MarkAliasOfRequest([property: JsonRequired] int CanonicalAuthorId);
