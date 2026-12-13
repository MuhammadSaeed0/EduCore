using EduCore.Api.Auth;
using EduCore.Domain.Centres;
using EduCore.Infrastructure.Tenancy;
using Microsoft.Extensions.Options;

namespace EduCore.Api.Tenancy;

/// <summary>
/// Resolves what the request host is, and stores it in the request-scoped tenant context:
/// <list type="bullet">
/// <item>A configured platform host: platform administration. Only auth and platform APIs exist there.</item>
/// <item>A registered centre domain: that centre. A suspended centre gets 403 on API requests;
/// the static shell still loads so it can explain.</item>
/// <item>Anything else: 404. No tenant data, no Angular shell, no default centre.</item>
/// <item>Platform APIs on any non-platform host: 404.</item>
/// </list>
/// Only the Host header is used. Client-supplied centre ids and X-Forwarded-Host are ignored.
/// </summary>
public sealed class TenantResolutionMiddleware(RequestDelegate next, IOptions<PlatformOptions> platformOptions)
{
    /// <summary>Endpoints that never touch tenant data and must work on any host.</summary>
    private static readonly PathString[] TenantAgnosticPaths = [new("/api/health")];

    /// <summary>API areas available on platform hosts.</summary>
    private static readonly PathString PlatformApiPath = new("/api/platform");

    private static readonly PathString[] PlatformApiPaths = [new("/api/auth"), PlatformApiPath];

    private readonly HashSet<string> _platformHosts = platformOptions.Value.Hosts
        .Select(CentreDomain.Normalize)
        .Where(h => h.Length > 0)
        .ToHashSet(StringComparer.Ordinal);

    public async Task InvokeAsync(HttpContext context, ITenantResolver resolver, ITenantContextSetter tenantContext)
    {
        var path = context.Request.Path;
        if (Array.Exists(TenantAgnosticPaths, p => path.StartsWithSegments(p)))
        {
            await next(context);
            return;
        }

        var isApi = path.StartsWithSegments("/api");
        var host = CentreDomain.Normalize(context.Request.Host.Host);

        if (_platformHosts.Contains(host))
        {
            if (isApi && !Array.Exists(PlatformApiPaths, p => path.StartsWithSegments(p)))
            {
                // A distinct code lets the client know it is on the platform site.
                await RejectAsync(context, isApi, StatusCodes.Status404NotFound, "platform_site",
                    "Not available on the platform site.", "غير متاح على موقع إدارة المنصة.");
                return;
            }

            tenantContext.SetPlatform();
            await next(context);
            return;
        }

        // Platform administration exists only on platform hosts; centre hosts do not know it.
        if (path.StartsWithSegments(PlatformApiPath))
        {
            await RejectAsync(context, isApi, StatusCodes.Status404NotFound, "not_found",
                "Not found.", "غير موجود.");
            return;
        }

        var tenant = await resolver.ResolveAsync(host, context.RequestAborted);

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
