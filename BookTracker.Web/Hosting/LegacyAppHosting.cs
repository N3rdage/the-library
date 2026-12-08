namespace BookTracker.Web.Hosting;

/// <summary>
/// The Blazor app (Bookcase legacy) lives under the path base /legacy/. The
/// root belongs to the paths listed in <see cref="RootPaths"/>; any other
/// request at the root is answered with a 302 to the same address under
/// /legacy/, so old bookmarks and installed shortcuts keep working. The
/// redirect is temporary on purpose: the root is handed to the Vue app later,
/// and a cached permanent redirect would outlive that.
///
/// /service-worker.js at the root answers with the retired worker
/// (wwwroot/retired-service-worker.js), which clears the old root worker's
/// caches (the catalog cache stays), unregisters it and reloads the pages it
/// controlled. The Blazor app's own worker is /legacy/service-worker.js.
/// </summary>
public static class LegacyAppHosting
{
    public const string BasePath = "/legacy";
    public const string ServiceWorkerPath = "/service-worker.js";
    public const string RetiredServiceWorkerFile = "retired-service-worker.js";

    /// <summary>The paths the root keeps; everything else at the root redirects under /legacy/.</summary>
    public static readonly IReadOnlyList<string> RootPaths =
    [
        "/api", "/openapi", "/warmup", "/.auth", VueAppHosting.BasePath, "/icons",
        "/manifest.webmanifest", ServiceWorkerPath,
    ];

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
    /// </summary>
    public static WebApplication UseLegacyErrorPages(this WebApplication app)
    {
        app.UseWhen(context => IsLegacyRequest(context.Request), branch =>
        {
            if (!app.Environment.IsDevelopment())
            {
                branch.UseExceptionHandler("/Error", createScopeForErrors: true);
            }

            // 404s re-execute through /NotFound so the user lands on the friendly
            // "page wandered off the shelf" view rather than the framework default.
            // Outside the environment check so dev gets the friendly page too: the
            // dev exception page only handles thrown exceptions, not 404s.
            branch.UseStatusCodePagesWithReExecute("/NotFound");
        });
        return app;
    }

    /// <summary>The root-owner middleware: the 302s and the retired root service worker.</summary>
    public static WebApplication UseLegacyRootRedirect(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            var request = context.Request;
            if (IsLegacyRequest(request))
            {
                if (!request.Path.HasValue)
                {
                    context.Response.Redirect($"{request.PathBase}/{request.QueryString}");
                    return;
                }

                await next(context);
                return;
            }

            if (request.Path.Equals(ServiceWorkerPath, StringComparison.OrdinalIgnoreCase))
            {
                await ServeRetiredServiceWorkerAsync(context);
                return;
            }

            if (RootPaths.Any(path => request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase)))
            {
                await next(context);
                return;
            }

            context.Response.Redirect($"{BasePath}{request.Path}{request.QueryString}");
        });
        return app;
    }

    private static async Task ServeRetiredServiceWorkerAsync(HttpContext context)
    {
        var environment = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
        var file = environment.WebRootFileProvider.GetFileInfo(RetiredServiceWorkerFile);
        if (!file.Exists || file.IsDirectory)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.ContentType = "text/javascript";
        context.Response.Headers.CacheControl = "no-cache";
        await context.Response.SendFileAsync(file, context.RequestAborted);
    }
}
