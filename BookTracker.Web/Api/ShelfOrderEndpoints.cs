using BookTracker.Application;
using BookTracker.Application.Shelf;

namespace BookTracker.Web.Api;

// The shelf order for the Vue front end: every live book grouped by top-level
// genre and in shelving order, as GetShelfOrder returns it.
public static class ShelfOrderEndpoints
{
    public static IEndpointRouteBuilder MapShelfOrderEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/shelf-order", GetAsync)
            .WithName("GetShelfOrder")
            .Produces<ShelfOrderView>();
        return app;
    }

    internal static async Task<IResult> GetAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetShelfOrder(), ct));
}
