using Microsoft.AspNetCore.Diagnostics;

namespace BookTracker.Web.Hosting;

/// <summary>
/// The Blazor app (Bookcase legacy) lives under the path base /legacy/; the
/// root belongs to the Vue app (see <see cref="VueAppHosting"/>). The server's
/// own root paths (<see cref="VueAppHosting.ServerPaths"/>) are not served again
/// under /legacy/: there they are a 404.
///
/// /service-worker.js at the root answers with the retired worker
/// (wwwroot/retired-service-worker.js), which unregisters the Blazor app's old
/// root worker and reloads the pages it controlled. The Blazor app's own worker
/// is /legacy/service-worker.js.
/// </summary>
public static class LegacyAppHosting
{
    public const string BasePath = "/legacy";
    public const string ServiceWorkerPath = "/service-worker.js";
    public const string RetiredServiceWorkerFile = "retired-service-worker.js";

    public static bool IsLegacyRequest(HttpRequest request) => request.PathBase.StartsWithSegments(BasePath);

    /// <summary>
    /// Strips the /legacy path base and routes after it, so Blazor's endpoints
    /// (pages, the _blazor hub, static assets) match the path under the base.
    /// </summary>
    public static WebApplication UseLegacyPathBase(this WebApplication app)
    {
        app.UsePathBase(BasePath);
        app.UseRouting();
        return app;
    }

    /// <summary>
    /// The friendly error and not-found pages are Blazor pages, so they apply
    /// to requests under /legacy/ only; /api keeps its ProblemDetails or bare status.
    ///
    /// Both re-executing handlers sit in the main pipeline, not in a branch for
    /// /legacy/: re-execution has to route the error path again, and a branched
    /// pipeline has no access to the app's routes. So everything outside /legacy/
    /// turns the status code pages off and handles its own exceptions as
    /// ProblemDetails before the /Error handler sees them.
    /// </summary>
    public static WebApplication UseLegacyErrorPages(this WebApplication app)
    {
        var isDevelopment = app.Environment.IsDevelopment();
        if (!isDevelopment)
        {
            app.UseExceptionHandler("/Error", createScopeForErrors: true);
        }

        // 404s re-execute through /NotFound so the user lands on the friendly
        // "page wandered off the shelf" view rather than the framework default.
        // Outside the environment check so dev gets the friendly page too: the
        // dev exception page only handles thrown exceptions, not 404s.
        app.UseStatusCodePagesWithReExecute("/NotFound");

        app.UseWhen(context => !IsLegacyRequest(context.Request), branch =>
        {
            branch.Use((context, next) =>
            {
                var statusCodePages = context.Features.Get<IStatusCodePagesFeature>();
                if (statusCodePages is not null)
                {
                    statusCodePages.Enabled = false;
                }
                return next(context);
            });

            if (!isDevelopment)
            {
                branch.UseExceptionHandler();
            }
        });
        return app;
    }

    /// <summary>
    /// The bare /legacy address (302 to /legacy/), the server's root paths
    /// under /legacy/ (404), and the retired root service worker.
    /// </summary>
    public static WebApplication UseLegacyAddresses(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (IsLegacyRequest(request))
            {
                if (!request.Path.HasValue)
                {
                    // Built from the constant base, so the target is always on this site;
                    // the request only supplies what follows the "?".
                    var query = request.QueryString.HasValue ? request.QueryString.Value![1..] : "";
                    context.Response.Redirect(query.Length == 0 ? BasePath + "/" : BasePath + "/?" + query);
                    return;
                }

                if (VueAppHosting.IsServerPath(request.Path))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
            }
            else if (request.Path.Equals(ServiceWorkerPath, StringComparison.OrdinalIgnoreCase))
            {
                await VueAppHosting.ServeWebRootScriptAsync(context, RetiredServiceWorkerFile);
                return;
            }

            await next(context);
        });
        return app;
    }
}
