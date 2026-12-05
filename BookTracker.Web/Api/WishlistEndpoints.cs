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
        app.MapGet("/wishlist/candidates", SearchCandidatesAsync)
            .RequireRateLimiting(OnlineEndpoints.RateLimitPolicy)
            .WithName("SearchWishlistCandidates")
            .Produces<IReadOnlyList<WishlistCandidateResponse>>()
            .ProducesValidationProblem();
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
        app.MapGet("/wishlist/gaps", GetSeriesGapsAsync)
            .WithName("GetWishlistSeriesGaps")
            .Produces<SeriesGapsResult>();
        app.MapPost("/wishlist/series/{seriesId:int}/slots", AddSeriesSlotsAsync)
            .Accepts<AddWishlistSeriesSlotsRequest>("application/json")
            .WithName("AddWishlistSeriesSlots")
            .Produces<WishlistSeriesSlotsResponse>()
            .ProducesValidationProblem();

        return app;
    }

    internal static async Task<IResult> GetAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetWishlist(), ct));

    // The wishlist page's "Find a book to add": `q` is the simple box (an
    // ISBN-shaped query is a single lookup, anything else a title / author
    // search), `title`, `author` and `isbn` the advanced fields (a filled ISBN
    // wins). A lookup provider failure propagates, as in LookupEndpoints.SearchAsync.
    internal static async Task<IResult> SearchCandidatesAsync(
        string? q,
        string? title,
        string? author,
        string? isbn,
        IDispatcher dispatcher,
        IBookLookupService lookup,
        CancellationToken ct)
    {
        var simple = q?.Trim();
        var t = title?.Trim();
        var a = author?.Trim();
        var rawIsbn = isbn?.Trim();
        if (string.IsNullOrEmpty(simple) && string.IsNullOrEmpty(t) && string.IsNullOrEmpty(a) && string.IsNullOrEmpty(rawIsbn))
            return ApiProblemDetails.Invalid("q", "Enter an ISBN, title or author to search.");

        if (!string.IsNullOrEmpty(simple))
        {
            return WishlistSearch.TryCleanIsbn(simple, out var cleaned)
                ? await LookupIsbnAsync(cleaned, dispatcher, lookup, ct)
                : await SearchTitleAuthorAsync(simple, null, lookup, ct);
        }

        if (!string.IsNullOrEmpty(rawIsbn))
        {
            return WishlistSearch.TryCleanIsbn(rawIsbn, out var cleaned)
                ? await LookupIsbnAsync(cleaned, dispatcher, lookup, ct)
                : ApiProblemDetails.Invalid("isbn", WishlistSearch.InvalidIsbnMessage);
        }

        return await SearchTitleAuthorAsync(
            string.IsNullOrEmpty(t) ? null : t, string.IsNullOrEmpty(a) ? null : a, lookup, ct);
    }

    private static async Task<IResult> LookupIsbnAsync(
        string isbn, IDispatcher dispatcher, IBookLookupService lookup, CancellationToken ct)
    {
        var hit = await lookup.LookupByIsbnAsync(isbn, ct);
        if (hit is null) return Results.Ok(Array.Empty<WishlistCandidateResponse>());

        var duplicate = await dispatcher.Query(new GetWishlistDuplicate(isbn), ct);
        return Results.Ok(new[]
        {
            new WishlistCandidateResponse(
                hit.Title, hit.Author,
                string.IsNullOrWhiteSpace(hit.Isbn) ? [] : [hit.Isbn],
                hit.CoverUrl, hit.Source,
                duplicate.OwnedBookId, duplicate.WishlistedItemId is not null),
        });
    }

    // Title / author hits are work-level, so they carry no ISBN and no duplicate check.
    private static async Task<IResult> SearchTitleAuthorAsync(
        string? title, string? author, IBookLookupService lookup, CancellationToken ct)
    {
        var hits = await lookup.SearchByTitleAuthorAsync(title, author, ct);
        return Results.Ok(hits
            .Select(c => new WishlistCandidateResponse(c.Title, c.Author, [], c.CoverUrl, "Open Library", null, false))
            .ToList());
    }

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

    internal static async Task<IResult> GetSeriesGapsAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetSeriesGaps(), ct));

    private const int MaxSeriesSlots = 100;

    // Adds placeholder wishlist stubs for the given series slots; answers how many were
    // new (0 when the series is gone or every slot is already covered). Bounded to 100 slots.
    internal static async Task<IResult> AddSeriesSlotsAsync(
        int seriesId, HttpContext context, IDispatcher dispatcher, CancellationToken ct)
    {
        var (request, problem) = await ApiProblemDetails.ReadBodyAsync<AddWishlistSeriesSlotsRequest>(context, ct);
        if (problem is not null) return problem;
        if (request?.Slots is not { Count: > 0 } slots)
            return ApiProblemDetails.Invalid("slots", "Pick at least one slot.");
        if (slots.Count > MaxSeriesSlots)
            return ApiProblemDetails.Invalid("slots", $"Add at most {MaxSeriesSlots} slots at a time.");
        if (slots.Any(s => s < 1))
            return ApiProblemDetails.Invalid("slots", "Each slot must be 1 or more.");

        var added = await dispatcher.Send(new AddWishlistSeriesSlots(seriesId, slots), ct);
        return Results.Ok(new WishlistSeriesSlotsResponse(added));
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

public sealed record AddWishlistSeriesSlotsRequest(IReadOnlyList<int>? Slots);

public sealed record WishlistSeriesSlotsResponse(int Added);

public sealed record WishlistBoughtResponse(int BookId);

public sealed record WishlistCandidateResponse(
    string? Title,
    string? Author,
    IReadOnlyList<string> Isbns,
    string? CoverUrl,
    string Source,
    int? OwnedBookId,
    bool OnWishlist);
