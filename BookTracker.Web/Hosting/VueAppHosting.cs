using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace BookTracker.Web.Hosting;

/// <summary>
/// Serves the Vue front end (bookcase-ui/, built by Vite into wwwroot/app/) at
/// the site root, beside the Blazor app at /legacy/. See docs/ADR-vue-front-end.md §3.
///
/// The root belongs to the Vue app, except the server's own paths in
/// <see cref="ServerPaths"/> and the Blazor app under /legacy/. A file in the
/// build is served as itself; any other GET or HEAD whose last segment has no
/// file extension gets index.html, and Vue Router takes it from there; the rest
/// is a bare 404. So a root address the Blazor app also answers (/books,
/// /_framework/...) is the Vue app's, never the Blazor app's.
///
/// The files are read from disk on each request, not through MapStaticAssets:
/// the csproj keeps wwwroot/app/ out of the static web assets manifest, because
/// that manifest is fixed at build time and Vite's output is written after it
/// (npm run build, then dotnet publish), or not at all in a plain dotnet build.
/// So a file Vite has built is always served and a file it has deleted never is.
/// With no index.html (no npm run build), every Vue address is a 404.
///
/// Addresses under /app/ (old bookmarks and installs) answer with a 302 to the
/// same path and query at the root; a temporary redirect, so no browser keeps
/// it cached for good.
/// /app/sw.js is the exception: it serves a worker that clears the old /app/
/// worker's caches and unregisters it (wwwroot/retired-app-service-worker.js).
/// </summary>
public static class VueAppHosting
{
    public const string BuildFolder = "app";
    public const string OldBasePath = "/app";
    public const string OldServiceWorkerPath = "/app/sw.js";
    public const string RetiredServiceWorkerFile = "retired-app-service-worker.js";

    /// <summary>The root paths the server answers itself; the Vue app never serves them.</summary>
    public static readonly IReadOnlyList<string> ServerPaths = ["/api", "/openapi", "/warmup", "/.auth"];

    /// <summary>
    /// The Vue app's own policy, sent on every response outside /legacy/; the
    /// Blazor pages get theirs from SecurityHeaders. script-src is 'self' alone:
    /// compiled single-file components need neither 'unsafe-inline' nor
    /// 'unsafe-eval', and the service worker registers from a file
    /// (registerSW.js), not an inline script. style-src needs 'unsafe-inline'
    /// because Vuetify writes its theme into a style element at run time and
    /// components set style attributes.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob: https:; connect-src 'self'; manifest-src 'self'; " +
        "worker-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    private const string NoCache = "no-cache";

    // Vite names every file under assets/ by its content hash, so a changed
    // file has a new name and the old one may be cached for good.
    private const string Immutable = "public, max-age=31536000, immutable";

    public static bool IsServerPath(PathString path) =>
        ServerPaths.Any(serverPath => path.StartsWithSegments(serverPath, StringComparison.OrdinalIgnoreCase));

    /// <summary>A request for the Vue app: at the root, outside the server's own paths.</summary>
    public static bool IsVueAppRequest(HttpRequest request) =>
        !LegacyAppHosting.IsLegacyRequest(request) && !IsServerPath(request.Path);

    public static WebApplication UseVueApp(this WebApplication app)
    {
        var build = new SubfolderFileProvider(app.Environment.WebRootFileProvider, BuildFolder);

        app.UseWhen(context => IsVueAppRequest(context.Request), branch =>
        {
            branch.Use(async (context, next) =>
            {
                var request = context.Request;
                if (request.Path.Equals(OldServiceWorkerPath, StringComparison.OrdinalIgnoreCase))
                {
                    await ServeWebRootScriptAsync(context, RetiredServiceWorkerFile);
                    return;
                }

                if (request.Path.StartsWithSegments(OldBasePath, StringComparison.OrdinalIgnoreCase, out var rest))
                {
                    // Always one leading slash: "//host" or "/\host" would leave the site.
                    var local = "/" + (rest.Value ?? "").TrimStart('/', '\\');
                    context.Response.Redirect($"{new PathString(local).ToUriComponent()}{request.QueryString}");
                    return;
                }

                await next(context);
            });

            branch.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = build,
                ContentTypeProvider = new FileExtensionContentTypeProvider(),
                OnPrepareResponse = file => file.Context.Response.Headers.CacheControl =
                    file.Context.Request.Path.StartsWithSegments("/assets") ? Immutable : NoCache,
            });

            branch.Run(context => ServeIndexAsync(context, build));
        });

        return app;
    }

    /// <summary>Serves a hand-written script from wwwroot with no-cache, or a 404 when it is missing.</summary>
    public static async Task ServeWebRootScriptAsync(HttpContext context, string file)
    {
        var environment = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
        var script = environment.WebRootFileProvider.GetFileInfo(file);
        if (!script.Exists || script.IsDirectory)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.ContentType = "text/javascript";
        context.Response.Headers.CacheControl = NoCache;
        await context.Response.SendFileAsync(script, context.RequestAborted);
    }

    private static async Task ServeIndexAsync(HttpContext context, IFileProvider build)
    {
        var request = context.Request;
        var index = build.GetFileInfo("index.html");
        var isClientRoute = (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            && !Path.GetFileName(request.Path.Value ?? "").Contains('.');
        if (!isClientRoute || !index.Exists || index.IsDirectory)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = NoCache;
        await context.Response.SendFileAsync(index, context.RequestAborted);
    }

    /// <summary>
    /// The web root's build folder as a root of its own, read through the web
    /// root's provider on every call, so the folder may appear after startup.
    /// </summary>
    private sealed class SubfolderFileProvider(IFileProvider inner, string folder) : IFileProvider
    {
        public IFileInfo GetFileInfo(string subpath) => inner.GetFileInfo(Combine(subpath));

        public IDirectoryContents GetDirectoryContents(string subpath) => inner.GetDirectoryContents(Combine(subpath));

        public IChangeToken Watch(string filter) => inner.Watch(Combine(filter));

        private string Combine(string subpath) => $"{folder}/{subpath.TrimStart('/')}";
    }
}
