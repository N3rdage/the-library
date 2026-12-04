using Microsoft.AspNetCore.RateLimiting;

namespace BookTracker.Web.Api;

// The one route group every /api endpoint is mapped on, so a new endpoint
// cannot miss the cross-site guard. Browsers label each request with
// Sec-Fetch-Site; a cross-site one is refused whatever the method, and so is a
// same-site one (a sibling origin) on a route under the shared online-lookup
// rate limit, which it could otherwise use up. A write must also carry
// X-Requested-With, which another site cannot add without a CORS preflight
// (Bookcase grants none). Bookshelf sends neither browser header and only
// reads, so it passes. A request carrying a bearer token may only read: the
// browser apps sign in with the Easy Auth session cookie and never send an
// Authorization header (Easy Auth passes the header through unchanged), so a
// bearer token on a write is Bookshelf's token, or a copy of it, being used
// for more than Bookshelf does.
public static class ApiGroup
{
    public static RouteGroupBuilder CreateApiGroup(this IEndpointRouteBuilder app) =>
        app.MapGroup("/api")
            .AddEndpointFilter(RefuseCrossSiteAsync)
            .AddEndpointFilter(ApiProblemDetails.MapExceptionsAsync);

    public static RouteGroupBuilder MapApi(this IEndpointRouteBuilder app)
    {
        var api = app.CreateApiGroup();
        api.MapCatalogEndpoints();
        api.MapWishlistEndpoints();
        api.MapOnlineEndpoints();
        api.MapLoanCalendarEndpoints();
        api.MapLookupEndpoints();
        api.MapBookEndpoints();
        api.MapWorkEndpoints();
        api.MapEditionEndpoints();
        api.MapCopyEndpoints();
        api.MapPickerEndpoints();
        return api;
    }

    private static ValueTask<object?> RefuseCrossSiteAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;

        if (IsRefused(request, IsRateLimited(context.HttpContext)))
            return Refuse("Cross-site requests are not allowed.");

        var isSafeMethod = HttpMethods.IsGet(request.Method)
            || HttpMethods.IsHead(request.Method)
            || HttpMethods.IsOptions(request.Method);
        if (!isSafeMethod && !request.Headers.ContainsKey("X-Requested-With"))
            return Refuse("The X-Requested-With header is required.");

        if (!isSafeMethod && CarriesBearerToken(request))
            return Refuse("A bearer token may only read.");

        return next(context);
    }

    private static bool CarriesBearerToken(HttpRequest request) =>
        request.Headers.Authorization.Any(value =>
            value is not null && value.TrimStart().StartsWith("Bearer", StringComparison.OrdinalIgnoreCase));

    // The rate limiter's partition only runs on rate-limited routes, so there
    // a refused request is exactly a cross-site or same-site one.
    internal static bool IsRefusedOnRateLimitedRoute(HttpRequest request) =>
        IsRefused(request, rateLimited: true);

    private static bool IsRefused(HttpRequest request, bool rateLimited)
    {
        var site = request.Headers["Sec-Fetch-Site"];
        return site == "cross-site" || (rateLimited && site == "same-site");
    }

    private static bool IsRateLimited(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName
            == OnlineEndpoints.RateLimitPolicy;

    private static ValueTask<object?> Refuse(string title) =>
        ValueTask.FromResult<object?>(Results.Problem(statusCode: 403, title: title));
}
