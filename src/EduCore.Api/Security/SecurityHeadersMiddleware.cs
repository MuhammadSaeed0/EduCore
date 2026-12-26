namespace EduCore.Api.Security;

/// <summary>
/// Browser hardening headers on every response, the unknown-host page and API errors included.
/// The client is served from this same origin and has no inline script, so scripts are limited to
/// 'self'. Styles allow inline because Angular adds component styles as &lt;style&gt; elements.
/// Images allow data: and blob: for the branding editor's preview of a chosen file.
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; " +
        "font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Added as the response starts, so error responses (whose headers the exception
        // handler clears) carry them too.
        context.Response.OnStarting(static state =>
        {
            var headers = ((HttpResponse)state).Headers;
            // A response with its own, stricter policy (uploaded images: sandboxed) keeps it.
            if (string.IsNullOrEmpty(headers.ContentSecurityPolicy))
            {
                headers.ContentSecurityPolicy = ContentSecurityPolicy;
            }

            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            // A page whose address is itself a secret (a report link) sends no referrer at all.
            if (string.IsNullOrEmpty(headers["Referrer-Policy"]))
            {
                headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            }

            // The camera reads attendance cards at the door (own pages only); the rest stays off.
            headers["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=(), payment=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            return Task.CompletedTask;
        }, context.Response);
        return next(context);
    }
}
