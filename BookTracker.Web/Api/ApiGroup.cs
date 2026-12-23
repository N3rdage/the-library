using Microsoft.AspNetCore.RateLimiting;

namespace BookTracker.Web.Api;

// The one route group every /api endpoint is mapped on, so a new endpoint
// cannot miss the cross-site guard. Browsers label each request with
// Sec-Fetch-Site; a cross-site one is refused whatever the method, and so is a
// same-site one (a sibling origin) on a rate-limited route (the online-lookup
// window, the AI window or the assistant window), which it could otherwise use up. A write must also carry
// X-Requested-With, which another site cannot add without a CORS preflight
// (Bookcase grants none). Bookshelf sends neither browser header and only
// reads, so it passes. A write carrying a token header is refused too: the
// browser apps sign in with the Easy Auth session cookie and send neither an
// Authorization header (Easy Auth passes it through unchanged) nor
// X-ZUMO-AUTH, the header for the Easy Auth session token that a bearer token
// can be exchanged for at /.auth/login/aad (the token store is on). Either one
// on a write is Bookshelf's token, or something got from it, used for more
// than Bookshelf does. If that exchange also sets the session cookie, a write
// with the cookie still passes as a browser's would; this check cannot tell.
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
        api.MapSeriesEndpoints();
        api.MapBookSetEndpoints();
        api.MapOnlineEndpoints();
        api.MapLoanCalendarEndpoints();
        api.MapLoanEndpoints();
        api.MapAuthorEndpoints();
        api.MapLookupEndpoints();
        api.MapAiEndpoints();
        api.MapAssistantEndpoints();
        api.MapBookEndpoints();
        api.MapWorkEndpoints();
        api.MapEditionEndpoints();
        api.MapEditionImageEndpoints();
        api.MapCopyEndpoints();
        api.MapPickerEndpoints();
        api.MapLibraryEndpoints();
        api.MapDuplicateEndpoints();
        api.MapDuplicateMergeEndpoints();
        api.MapDuplicateBookPairEndpoints();
        api.MapTidyEndpoints();
        api.MapReconEndpoints();
        api.MapGenreEndpoints();
        api.MapPublisherEndpoints();
        api.MapShelfOrderEndpoints();
        api.MapDocumentEndpoints();
        api.MapHomeEndpoints();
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

        if (!isSafeMethod && CarriesTokenHeader(request))
            return Refuse("A bearer token may only read.");

        return next(context);
    }

    private static bool CarriesTokenHeader(HttpRequest request) =>
        request.Headers.ContainsKey("X-ZUMO-AUTH")
        || request.Headers.Authorization.Any(value =>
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
            is OnlineEndpoints.RateLimitPolicy or AiEndpoints.RateLimitPolicy or AssistantEndpoints.RateLimitPolicy;

    private static ValueTask<object?> Refuse(string title) =>
        ValueTask.FromResult<object?>(Results.Problem(statusCode: 403, title: title));
}
