using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data.Models;

namespace BookTracker.Web.Api;

// The Edit copy dialog's read and save for the Vue front end: what
// CopyFormDialogViewModel's InitializeForEditAsync and SaveAsync do. Adding a
// copy is BookEndpoints' AddCopyToEdition.
public static class CopyEndpoints
{
    public static IEndpointRouteBuilder MapCopyEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/copies/{copyId:int}/edit-form", GetEditFormAsync)
            .WithName("GetCopyEditForm")
            .Produces<CopyEditFormResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
        app.MapPut("/copies/{copyId:int}", UpdateCopyAsync)
            .Accepts<UpdateCopyRequest>("application/json")
            .WithName("UpdateCopy")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return app;
    }

    // The acquired date comes as the day a date input holds.
    internal static async Task<IResult> GetEditFormAsync(int copyId, IDispatcher dispatcher, CancellationToken ct)
    {
        var copy = await dispatcher.Query(new GetCopyForEdit(copyId), ct);
        return copy is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That copy was not found.")
            : Results.Ok(new CopyEditFormResponse(
                copy.Id,
                copy.Condition,
                copy.DateAcquired?.ToString("yyyy-MM-dd"),
                copy.Notes,
                copy.Label));
    }

    // A missing copy is the filter's 404; a label over the limit is its 409.
    internal static async Task<IResult> UpdateCopyAsync(
        int copyId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<UpdateCopyRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (!Enum.IsDefined(request.Condition))
            return ApiProblemDetails.Invalid("condition", "That is not a condition.");

        await dispatcher.Send(new UpdateCopy(copyId, request.Condition, request.DateAcquired, request.Notes, request.Label), ct);
        return Results.NoContent();
    }
}

public sealed record CopyEditFormResponse(int Id, BookCondition Condition, string? DateAcquired, string? Notes, string? Label);

public sealed record UpdateCopyRequest([property: JsonRequired] BookCondition Condition, DateTime? DateAcquired, string? Notes, string? Label);
