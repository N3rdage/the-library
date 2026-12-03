using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Web.Services;

namespace BookTracker.Web.Api;

// The Add page's lookups for the Vue front end: what BookAddViewModel's ISBN
// lookup, title/author search and series suggestion do server-side.
public static class LookupEndpoints
{
    public static IEndpointRouteBuilder MapLookupEndpoints(this IEndpointRouteBuilder app)
    {
        var lookups = app.MapGroup("/lookups");
        lookups.MapGet("/isbn/{isbn}", LookupIsbnAsync)
            .WithName("LookupIsbn")
            .Produces<IsbnLookupResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound);
        lookups.MapGet("/search", SearchAsync)
            .WithName("SearchEditionCandidates")
            .Produces<IReadOnlyList<BookSearchCandidate>>()
            .ProducesValidationProblem();
        lookups.MapGet("/series-suggestion", SuggestSeriesAsync)
            .WithName("SuggestSeries")
            .Produces<SeriesMatch>()
            .Produces(StatusCodes.Status204NoContent);
        return app;
    }

    internal static async Task<IResult> LookupIsbnAsync(
        string isbn,
        IDispatcher dispatcher,
        IBookLookupService lookup,
        SeriesMatchService seriesMatch,
        CancellationToken ct)
    {
        var clean = new string(isbn.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (clean.Length is not (10 or 13))
            return ApiProblemDetails.Invalid("isbn", "An ISBN has 10 or 13 characters once spaces and hyphens are removed.");

        var existing = await dispatcher.Query(new FindEditionByIsbn(clean), ct);
        if (existing is not null)
            return Results.Ok(new IsbnLookupResponse(existing, null, null));

        var result = await lookup.LookupByIsbnAsync(clean, ct);
        if (result is null)
            return Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found",
                detail: $"No match found for ISBN {isbn}.");

        return Results.Ok(new IsbnLookupResponse(null, result, await seriesMatch.FindMatchAsync(result)));
    }

    internal static async Task<IResult> SearchAsync(
        string? title,
        string? author,
        IBookLookupService lookup,
        CancellationToken ct)
    {
        var t = title?.Trim();
        var a = author?.Trim();
        if (string.IsNullOrEmpty(t) && string.IsNullOrEmpty(a))
            return ApiProblemDetails.Invalid("title", "Enter a title or author to search.");

        return Results.Ok(await lookup.SearchEditionCandidatesAsync(t, a, hints: null, ct));
    }

    // 204 rather than a null body: "no suggestion" is a normal answer, and a
    // typed client then never has to model a JSON null.
    internal static async Task<IResult> SuggestSeriesAsync(
        string? title,
        string? author,
        SeriesMatchService seriesMatch)
    {
        var match = await seriesMatch.FindMatchAsync(title, author);
        return match is null ? Results.NoContent() : Results.Ok(match);
    }
}

public sealed record IsbnLookupResponse(
    ExistingBookMatch? Existing,
    BookLookupResult? Match,
    SeriesMatch? SeriesSuggestion);
