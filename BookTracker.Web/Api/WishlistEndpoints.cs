using BookTracker.Application;
using BookTracker.Application.Catalog;
using BookTracker.Application.Wishlist;
using BookTracker.Data.Models;
using BookTracker.Web.Services;

namespace BookTracker.Web.Api;

// Second member of the *Endpoints.cs convention started by
// CatalogEndpoints.cs. Auth: same Easy Auth platform-layer gate as
// every other route in the app; Easy Auth is configured in
// infra/modules/app-config.bicep.
public static class WishlistEndpoints
{
    public static IEndpointRouteBuilder MapWishlistEndpoints(this IEndpointRouteBuilder app)
    {
        // GET /api/wishlist-snapshot — slim wishlist JSON for the
        // future BookTracker.Mobile companion's offline read view.
        // Unlike the catalog snapshot (already consumed by /bookshop
        // today) this endpoint has no current Web caller; it ships
        // as the contract MAUI will code against. See
        // docs/mobile-app-design.md.
        app.MapGet("/wishlist-snapshot", async (
            IDispatcher dispatcher,
            CancellationToken ct) =>
        {
            var snapshot = await dispatcher.Query(
                new GetWishlistSnapshot(BuildInfo.ShortSha ?? "dev"), ct);
            return Results.Ok(snapshot);
        });

        app.MapGet("/wishlist", GetAsync)
            .WithName("GetWishlist")
            .Produces<IReadOnlyList<WishlistRow>>();
        app.MapPost("/wishlist", AddAsync)
            .Accepts<AddWishlistItemRequest>("application/json")
            .WithName("AddWishlistItem")
            .Produces<WishlistItemResult>(StatusCodes.Status201Created)
            .ProducesValidationProblem();
        app.MapDelete("/wishlist/{itemId:int}", RemoveAsync)
            .WithName("RemoveWishlistItem")
            .Produces(StatusCodes.Status204NoContent);
        app.MapPost("/wishlist/{itemId:int}/bought", MarkBoughtAsync)
            .WithName("MarkWishlistItemBought")
            .Produces<WishlistBoughtResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    internal static async Task<IResult> GetAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetWishlist(), ct));

    // A blank title, an unknown priority name or an over-long field is a 400.
    internal static async Task<IResult> AddAsync(HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AddWishlistItemRequest>(context, ct);
        if (problem is not null) return problem;
        if (request is null)
            return ApiProblemDetails.Invalid("body", "A request body is required.");
        if (string.IsNullOrWhiteSpace(request.Title))
            return ApiProblemDetails.Invalid("title", "A title is required.");

        var priority = WishlistPriority.Medium;
        if (!string.IsNullOrWhiteSpace(request.Priority) && !TryParseName(request.Priority, out priority))
            return ApiProblemDetails.Invalid("priority", "Use High, Medium or Low.");

        var isbns = request.Isbns ?? [];
        if (isbns.Any(i => i is null))
            return ApiProblemDetails.Invalid("isbns", "Each ISBN must be text.");
        // The aggregate trims each field, so the column limits apply to the trimmed values.
        if (ApiProblemDetails.FirstTooLong(
                ("title", request.Title.Trim(), 300),
                ("author", request.Author?.Trim(), 200),
                ("coverUrl", request.CoverUrl?.Trim(), 500)) is { } tooLong)
            return tooLong;
        if (isbns.Any(i => i.Trim().Length > 20))
            return ApiProblemDetails.Invalid("isbns", "Use at most 20 characters per ISBN.");

        var result = await dispatcher.Send(
            new AddWishlistItem(request.Title, request.Author, priority, isbns, request.CoverUrl), ct);
        return result is null
            ? ApiProblemDetails.Invalid("title", "A title is required.")
            : TypedResults.Created((string?)null, result);
    }

    // Removing an item that is already gone is still a 204.
    internal static async Task<IResult> RemoveAsync(int itemId, IDispatcher dispatcher, CancellationToken ct)
    {
        await dispatcher.Send(new RemoveWishlistItem(itemId), ct);
        return Results.NoContent();
    }

    internal static async Task<IResult> MarkBoughtAsync(int itemId, IDispatcher dispatcher, CancellationToken ct)
    {
        var bookId = await dispatcher.Send(new MarkWishlistItemBought(itemId), ct);
        return bookId is { } id
            ? Results.Ok(new WishlistBoughtResponse(id))
            : Results.Problem(
                statusCode: StatusCodes.Status404NotFound, title: "Not found", detail: "That wishlist item no longer exists.");
    }

    // Enum.TryParse accepts numeric strings, so only a defined name that does not
    // start like a number is accepted.
    private static bool TryParseName<T>(string value, out T result) where T : struct, Enum
    {
        var name = value.Trim();
        return Enum.TryParse(name, ignoreCase: true, out result)
            && Enum.IsDefined(result)
            && char.IsLetter(name[0]);
    }
}

public sealed record AddWishlistItemRequest(
    string? Title, string? Author, string? Priority, IReadOnlyList<string>? Isbns, string? CoverUrl);

public sealed record WishlistBoughtResponse(int BookId);
