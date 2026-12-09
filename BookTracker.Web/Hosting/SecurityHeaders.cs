using System.Security.Cryptography;

namespace BookTracker.Web.Hosting;

/// <summary>
/// Baseline security response headers. The CSP carries a per-request script
/// nonce (read it with <see cref="GetCspNonce"/>) and covers everything under
/// /legacy/, the Blazor app; every response outside /legacy/ carries the Vue
/// app's policy (<see cref="VueAppHosting.ContentSecurityPolicy"/>) instead.
/// The other four headers apply everywhere.
/// </summary>
public static class SecurityHeaders
{
    private const string NonceKey = "BookTracker.CspNonce";

    public static string GetCspNonce(this HttpContext context) =>
        context.Items[NonceKey] as string
        ?? throw new InvalidOperationException("UseSecurityHeaders has not run for this request.");

    /// <summary>
    /// img-src allows any HTTPS source because cover art comes from many
    /// external providers; style-src keeps 'unsafe-inline' for MudBlazor's
    /// inline style attributes.
    /// </summary>
    public static string BuildContentSecurityPolicy(string nonce) =>
        "default-src 'self'; " +
        $"script-src 'self' 'nonce-{nonce}'; " +
        "style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; " +
        "font-src 'self' https://fonts.gstatic.com; " +
        "img-src 'self' data: blob: https:; " +
        "connect-src 'self'; " +
        "media-src 'self' blob:; " +
        "object-src 'none'; " +
        "frame-ancestors 'none'; " +
        "base-uri 'self'; " +
        "form-action 'self'";

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            var headers = context.Response.Headers;
            headers["X-Frame-Options"] = "DENY";
            headers["X-Content-Type-Options"] = "nosniff";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            // The /bookshop barcode scanner uses getUserMedia, so the camera stays open to this origin.
            headers["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=(), payment=()";

            if (LegacyAppHosting.IsLegacyRequest(context.Request))
            {
                var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
                context.Items[NonceKey] = nonce;
                headers.ContentSecurityPolicy = BuildContentSecurityPolicy(nonce);
            }
            else
            {
                headers.ContentSecurityPolicy = VueAppHosting.ContentSecurityPolicy;
            }

            return next(context);
        });
}
