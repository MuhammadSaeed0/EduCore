using EduCore.Api.Auth;
using EduCore.Infrastructure.Students;

namespace EduCore.Api.Reports;

/// <summary>
/// The page a guardian opens from a report link: /r/{token}. It is the Angular shell like every
/// page, but answers 404 when the link opens nothing, and asks browsers, search engines and
/// proxies to keep no trace of the address, since the address is all it takes to read the report.
/// </summary>
public static class SharedReportPage
{
    public static IEndpointConventionBuilder MapSharedReportPage(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapMethods("/r/{token}", [HttpMethods.Get, HttpMethods.Head], ServeAsync)
            .AllowAnonymous()
            .RequireRateLimiting(AuthSetup.SharedReportRateLimitPolicy);

    public static void KeepPrivate(HttpResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers.CacheControl = "no-store";
        response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        response.Headers["Referrer-Policy"] = "no-referrer";
    }

    private static async Task ServeAsync(string token, HttpContext context, ReportLinkService links, IWebHostEnvironment environment)
    {
        KeepPrivate(context.Response);
        if (!await links.OpensAsync(token, context.RequestAborted))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
        }

        var shell = environment.WebRootFileProvider.GetFileInfo("index.html");
        if (!shell.Exists)
        {
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.ContentLength = shell.Length;
        if (!HttpMethods.IsHead(context.Request.Method))
        {
            await context.Response.SendFileAsync(shell, context.RequestAborted);
        }
    }
}
