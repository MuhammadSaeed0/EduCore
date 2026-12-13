using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EduCore.Api.Platform;

/// <summary>
/// Answers 404 unless the request arrived on a platform host. The resolution middleware already
/// answers 404 for platform APIs on centre hosts before authentication runs; this is a second
/// check next to the controller, in case the middleware's path rules ever change.
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class PlatformOnlyAttribute : Attribute, IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var tenant = context.HttpContext.RequestServices.GetRequiredService<ITenantContext>();
        if (!tenant.IsPlatform)
        {
            context.Result = new NotFoundObjectResult(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Not found.",
                Extensions = { ["code"] = "not_found" },
            });
        }
    }
}
