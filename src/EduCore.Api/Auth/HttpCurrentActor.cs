using System.Globalization;
using System.Security.Claims;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Tenancy;

namespace EduCore.Api.Auth;

/// <summary>The signed-in user of the current request, from the authentication cookie.</summary>
internal sealed class HttpCurrentActor(IHttpContextAccessor accessor) : ICurrentActor
{
    /// <summary>Read from the request's own scope, not from a scope bound to a centre.</summary>
    public bool OnPlatformSite =>
        accessor.HttpContext?.RequestServices.GetService<ITenantContext>()?.IsPlatform == true;

    public Actor? Actor
    {
        get
        {
            var user = accessor.HttpContext?.User;
            var id = user?.FindFirstValue(ClaimTypes.NameIdentifier);
            return user?.Identity?.IsAuthenticated == true && id is not null
                ? new Actor(int.Parse(id, CultureInfo.InvariantCulture), user.FindFirstValue(EduCoreClaims.FullName) ?? "")
                : null;
        }
    }
}
