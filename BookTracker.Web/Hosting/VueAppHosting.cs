using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.StaticFiles;

namespace BookTracker.Web.Hosting;

/// <summary>
/// Serves the Vue front end (bookcase-ui/, built by Vite into wwwroot/app/)
/// under /app/, beside the Blazor app at /legacy/. See docs/ADR-vue-front-end.md §3.
///
/// The files are read from disk on each request, not through MapStaticAssets:
/// the csproj keeps wwwroot/app/ out of the static web assets manifest, because
/// that manifest is fixed at build time and Vite's output is written after it
/// (npm run build, then dotnet publish), or not at all in a plain dotnet build.
/// So a file Vite has built is always served and a file it has deleted never is.
/// With no index.html (no npm run build), everything under /app/ is a 404.
/// </summary>
public static class VueAppHosting
{
    public const string BasePath = "/app";
    public const string IndexFile = "app/index.html";

    /// <summary>
    /// The Vue app's own policy; the Blazor pages get theirs from SecurityHeaders.
    /// script-src is 'self' alone: compiled single-file components need neither
    /// 'unsafe-inline' nor 'unsafe-eval', and the service worker registers from
    /// a file (registerSW.js), not an inline script. style-src needs
    /// 'unsafe-inline' because Vuetify writes its theme into a style element at
    /// run time and components set style attributes.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob: https:; connect-src 'self'; manifest-src 'self'; " +
        "worker-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    private const string NoCache = "no-cache";

    // Vite names every file under assets/ by its content hash, so a changed
    // file has a new name and the old one may be cached for good.
    private const string Immutable = "public, max-age=31536000, immutable";

    /// <summary>
    /// A request for the Vue app: under /app/ at the root. /legacy/app/ is the
    /// Blazor app's path base in front of it, not the Vue app.
    /// </summary>
    public static bool IsVueAppRequest(HttpRequest request) =>
        !request.PathBase.HasValue && request.Path.StartsWithSegments(BasePath);

    public static WebApplication MapVueApp(this WebApplication app)
    {
        var contentTypes = new FileExtensionContentTypeProvider();

        app.UseWhen(context => IsVueAppRequest(context.Request), branch =>
        {
            branch.Use((context, next) =>
            {
                context.Response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
                // A 404 under /app/ stays a bare 404: the re-executed Blazor
                // NotFound page would render under this policy, which blocks
                // the inline scripts it relies on.
                var statusCodePages = context.Features.Get<IStatusCodePagesFeature>();
                if (statusCodePages is not null)
                {
                    statusCodePages.Enabled = false;
                }
                return next(context);
            });

            branch.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = app.Environment.WebRootFileProvider,
                ContentTypeProvider = contentTypes,
                OnPrepareResponse = file => file.Context.Response.Headers.CacheControl =
                    file.Context.Request.Path.StartsWithSegments($"{BasePath}/assets") ? Immutable : NoCache,
            });
        });

        // Client-side routes: any path under /app/ whose last segment has no
        // file extension gets index.html, and Vue Router takes it from there.
        app.MapFallback($"{BasePath}/{{**path:nonfile}}", ServeIndexAsync)
            .WithMetadata(new HttpMethodMetadata([HttpMethods.Get, HttpMethods.Head]));

        return app;
    }

    private static async Task ServeIndexAsync(HttpContext context)
    {
        var environment = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
        var index = environment.WebRootFileProvider.GetFileInfo(IndexFile);
        if (!IsVueAppRequest(context.Request) || !index.Exists || index.IsDirectory)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = NoCache;
        await context.Response.SendFileAsync(index, context.RequestAborted);
    }
}
