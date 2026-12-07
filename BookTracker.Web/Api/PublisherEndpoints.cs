using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Publishers;

namespace BookTracker.Web.Api;

// Publisher administration for the Vue front end: the publisher list with each
// one's edition count, the editions behind one publisher, and the rename, merge
// and delete writes of PublisherListViewModel. Each handler dispatches the
// existing Application query or command, whose rules (a taken name, a publisher
// still referenced by editions) stay there. A success is a 200 with the
// command's message; a refusal is a 409 carrying its text; a publisher that no
// longer exists (the commands answer with no message) is a 404. A blank new name
// and a merge into the same publisher are refused here as 409s, because the
// commands report both as the same silent no-op as a missing row. The editions
// of an unknown publisher are an empty list, as the query returns.
public static class PublisherEndpoints
{
    public static IEndpointRouteBuilder MapPublisherEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/publishers", ListAsync)
            .WithName("GetPublishers")
            .Produces<IReadOnlyList<PublisherRow>>();
        app.MapGet("/publishers/{id:int}/editions", EditionsAsync)
            .WithName("GetPublisherEditions")
            .Produces<PublisherDetail>();
        app.MapPut("/publishers/{id:int}/name", RenameAsync)
            .Accepts<RenamePublisherRequest>("application/json")
            .WithName("RenamePublisher")
            .Produces<PublisherMessageResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/publishers/{id:int}/merge", MergeAsync)
            .Accepts<MergePublisherRequest>("application/json")
            .WithName("MergePublisher")
            .Produces<PublisherMessageResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapDelete("/publishers/{id:int}", DeleteAsync)
            .WithName("DeletePublisher")
            .Produces<PublisherMessageResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    internal static async Task<IResult> ListAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetPublisherList(), ct));

    internal static async Task<IResult> EditionsAsync(int id, IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetPublisherEditions(id), ct));

    internal static async Task<IResult> RenameAsync(int id, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<RenamePublisherRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        var name = request.Name ?? "";
        if (string.IsNullOrWhiteSpace(name))
            return Conflict("A publisher needs a name.");

        return ToResult(await dispatcher.Send(new RenamePublisher(id, name), ct));
    }

    internal static async Task<IResult> MergeAsync(int id, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<MergePublisherRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");

        if (request.TargetPublisherId == id)
            return Conflict("A publisher cannot be merged into itself.");

        return ToResult(await dispatcher.Send(new MergePublishers(id, request.TargetPublisherId), ct));
    }

    internal static async Task<IResult> DeleteAsync(int id, IDispatcher dispatcher, CancellationToken ct) =>
        ToResult(await dispatcher.Send(new DeleteUnusedPublisher(id), ct));

    // The commands report a missing publisher as a result with no message, so a
    // refusal (which always carries one) is told apart from it by that.
    private static IResult ToResult(PublisherAdminResult result)
    {
        if (result.Changed)
            return Results.Ok(new PublisherMessageResponse(result.Message ?? ""));

        if (result.Message is null)
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That publisher no longer exists.");

        return Conflict(result.Message);
    }

    private static IResult Conflict(string message) =>
        Results.Problem(statusCode: StatusCodes.Status409Conflict, title: "Conflict", detail: message);
}

public sealed record PublisherMessageResponse(string Message);

public sealed record RenamePublisherRequest([property: JsonRequired] string? Name);

public sealed record MergePublisherRequest([property: JsonRequired] int TargetPublisherId);
