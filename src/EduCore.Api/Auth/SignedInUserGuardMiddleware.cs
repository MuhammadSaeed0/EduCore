using System.Globalization;
using System.Security.Claims;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Tenancy;

namespace EduCore.Api.Auth;

/// <summary>
/// Runs after authentication. A sign-in cookie only counts on a host it belongs to:
/// centre staff on their own centre's domains, platform administrators on platform hosts.
/// Otherwise (for example a cookie copied to another centre's domain) the request is
/// treated as anonymous, whatever authorization attributes the endpoint uses.
/// </summary>
public sealed class SignedInUserGuardMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context, ITenantContext tenant)
    {
        var user = context.User;
        if (user.Identity?.IsAuthenticated == true && !BelongsHere(user, tenant))
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity());
        }

        return next(context);
    }

    private static bool BelongsHere(ClaimsPrincipal user, ITenantContext tenant)
    {
        var centreClaim = user.FindFirstValue(EduCoreClaims.CentreId);

        if (tenant.IsResolved)
        {
            return centreClaim == tenant.CentreId.ToString(CultureInfo.InvariantCulture);
        }

        if (tenant.IsPlatform)
        {
            return centreClaim is null && user.IsInRole(Roles.PlatformAdmin);
        }

        return false;
    }
}
