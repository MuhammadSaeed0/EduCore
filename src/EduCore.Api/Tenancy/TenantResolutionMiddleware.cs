using EduCore.Infrastructure.Tenancy;

namespace EduCore.Api.Tenancy;

/// <summary>
/// Resolves the centre for every request from the Host header and stores it in the
/// request-scoped tenant context.
/// <list type="bullet">
/// <item>Unknown host: 404. No tenant data, no Angular shell, no default centre.</item>
/// <item>Suspended centre: API requests get 403; the static shell still loads so it can explain.</item>
/// </list>
/// Only the Host header is used. Client-supplied centre ids and X-Forwarded-Host are ignored.
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next)
{
    /// <summary>Endpoints that never touch tenant data and must work on any host.</summary>
    private static readonly PathString[] TenantAgnosticPaths = [new("/api/health")];

    public async Task InvokeAsync(HttpContext context, ITenantResolver resolver, ITenantContextSetter tenantContext)
    {
        var path = context.Request.Path;
        if (Array.Exists(TenantAgnosticPaths, p => path.StartsWithSegments(p)))
        {
            await next(context);
            return;
        }

        var isApi = path.StartsWithSegments("/api");
        var tenant = await resolver.ResolveAsync(context.Request.Host.Host, context.RequestAborted);

        if (tenant is null)
        {
            await RejectAsync(context, isApi, StatusCodes.Status404NotFound, "unknown_domain",
                "This domain is not registered.", "هذا النطاق غير مسجل.");
            return;
        }

        if (!tenant.IsActive && isApi)
        {
            await RejectAsync(context, isApi, StatusCodes.Status403Forbidden, "centre_suspended",
                "This centre is currently suspended.", "هذا السنتر موقوف حاليًا.");
            return;
        }

        tenantContext.SetTenant(tenant);
        await next(context);
    }

    private static async Task RejectAsync(HttpContext context, bool isApi, int status, string code, string title, string arabicMessage)
    {
        context.Response.StatusCode = status;
        context.Response.Headers.CacheControl = "no-store";

        if (isApi)
        {
            await Results.Problem(
                statusCode: status,
                title: title,
                extensions: new Dictionary<string, object?> { ["code"] = code })
                .ExecuteAsync(context);
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(
            $"<!doctype html><html lang=\"ar\" dir=\"rtl\"><head><meta charset=\"utf-8\"><title>EduCore</title></head>" +
            $"<body style=\"font-family:system-ui,sans-serif;text-align:center;padding:4rem 1rem\"><p>{arabicMessage}</p></body></html>",
            context.RequestAborted);
    }
}
