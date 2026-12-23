using BookTracker.Application;
using BookTracker.Application.Books;
using BookTracker.Data.Models;

namespace BookTracker.Web.Api;

// The collection recon list for the Vue front end: books flagged as possible
// collections (Suspected) or collections nobody has checked (NotVerified), by
// title, with the count of each. The optional state filter is Suspected or
// NotVerified by name (any case), never a number; anything else is a 400.
// Drew answers each book through PUT /books/{id}/collection-state.
public static class ReconEndpoints
{
    public static IEndpointRouteBuilder MapReconEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/recon/collections", GetCollectionsAsync)
            .WithName("GetCollectionRecon")
            .Produces<CollectionReconResult>()
            .ProducesValidationProblem();
        return app;
    }

    internal static async Task<IResult> GetCollectionsAsync(
        string? state, IDispatcher dispatcher, CancellationToken ct)
    {
        BookCollectionState? filter = null;
        if (!string.IsNullOrWhiteSpace(state))
        {
            var text = state.Trim();
            if (text.All(char.IsDigit) || text.Contains(',')
                || !Enum.TryParse<BookCollectionState>(text, ignoreCase: true, out var parsed)
                || !GetCollectionRecon.IsReconState(parsed))
                return ApiProblemDetails.Invalid("state", "Use Suspected or NotVerified.");
            filter = parsed;
        }

        return Results.Ok(await dispatcher.Query(new GetCollectionRecon(filter), ct));
    }
}
