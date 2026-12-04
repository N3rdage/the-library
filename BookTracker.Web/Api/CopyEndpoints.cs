using System.Text.Json.Serialization;
using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data.Models;
using BookTracker.Web.Services;

namespace BookTracker.Web.Api;

// The copy dialogs' reads and writes for the Vue front end: what
// CopyFormDialogViewModel's InitializeForEditAsync and SaveAsync do, and the
// removal, restore and wishlist offer of the book detail page. Adding a copy
// is BookEndpoints' AddCopyToEdition.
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
        app.MapPost("/copies/{copyId:int}/removal", RemoveCopyAsync)
            .Accepts<RemoveCopyRequest>("application/json")
            .WithName("RemoveCopyFromCollection")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapDelete("/copies/{copyId:int}/removal", RestoreCopyAsync)
            .WithName("RestoreCopyToCollection")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        app.MapPost("/books/{bookId:int}/copies/{copyId:int}/wishlist", AddToWishlistAsync)
            .WithName("AddCopyToWishlist")
            .Produces<WishlistOfferResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);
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

    // A missing copy is the filter's 404; a copy on loan, already removed, or a
    // note over the limit is its 409.
    internal static async Task<IResult> RemoveCopyAsync(
        int copyId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<RemoveCopyRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (!Enum.IsDefined(request.Reason) || request.Reason == CopyDisposition.Owned)
            return ApiProblemDetails.Invalid("reason", "That is not a reason a copy leaves the collection.");

        await dispatcher.Send(new RemoveCopyFromCollection(copyId, request.Reason, request.RemovedOn, request.Note), ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> RestoreCopyAsync(int copyId, IDispatcher dispatcher, CancellationToken ct)
    {
        await dispatcher.Send(new RestoreCopyToCollection(copyId), ct);
        return Results.NoContent();
    }

    // The offer made after a copy is lost or damaged: the book of the copy goes
    // on the wishlist unless it is already there.
    internal static async Task<IResult> AddToWishlistAsync(
        int bookId, int copyId, IDispatcher dispatcher, CancellationToken ct)
    {
        var book = await dispatcher.Query(new GetBookDetail(bookId), ct);
        var edition = book?.Editions.FirstOrDefault(e => e.Copies.Any(c => c.Id == copyId));
        if (book is null || edition is null)
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That copy was not found.");

        var outcome = await WishlistOffer.AddAsync(dispatcher, book, edition, ct);
        return Results.Ok(new WishlistOfferResponse(outcome));
    }
}

public sealed record CopyEditFormResponse(int Id, BookCondition Condition, string? DateAcquired, string? Notes, string? Label);

public sealed record UpdateCopyRequest([property: JsonRequired] BookCondition Condition, DateTime? DateAcquired, string? Notes, string? Label);

public sealed record RemoveCopyRequest([property: JsonRequired] CopyDisposition Reason, [property: JsonRequired] DateOnly RemovedOn, string? Note);

public sealed record WishlistOfferResponse(WishlistOfferOutcome Outcome);
