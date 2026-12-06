using BookTracker.Application;
using BookTracker.Application.Home;
using BookTracker.Web.Services;

namespace BookTracker.Web.Api;

// What the Vue Home page and app footer read: the library dashboard (totals plus
// the top-10 authors and genres, from GetHomeDashboard) and the running build.
// Auth: the same Easy Auth platform-layer gate as every other /api route
// (configured in infra/modules/app-config.bicep).
public static class HomeEndpoints
{
    public static IEndpointRouteBuilder MapHomeEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/home/dashboard", GetDashboardAsync)
            .WithName("GetHomeDashboard")
            .Produces<HomeDashboard>();
        app.MapGet("/app-info", GetAppInfo)
            .WithName("GetAppInfo")
            .Produces<AppInfoResponse>();
        return app;
    }

    /// <summary>The deployed build: the short commit SHA and the link to that
    /// commit, both null on a local build with no SHA (the footer then shows no
    /// version).</summary>
    public sealed record AppInfoResponse(string? ShortSha, string? CommitUrl);

    internal static async Task<IResult> GetDashboardAsync(IDispatcher dispatcher, CancellationToken ct) =>
        Results.Ok(await dispatcher.Query(new GetHomeDashboard(), ct));

    internal static IResult GetAppInfo() =>
        Results.Ok(new AppInfoResponse(BuildInfo.ShortSha, BuildInfo.CommitUrl));
}
