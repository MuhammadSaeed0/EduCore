using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EduCore.Api.Auth;

/// <summary>
/// Lets the action run only for a manager or an employee given this permission (read from the
/// database on each request, see <see cref="StaffAccess"/>). Otherwise 403 with code
/// <c>permission_denied</c>, the permission's key and an Arabic message. Runs after authorization,
/// so signed-out users still get 401, and after <c>RequireFeature</c>, so a switched-off feature
/// is reported as such. May be repeated: every listed permission is needed.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequirePermissionAttribute(StaffRights permission) : Attribute, IAsyncActionFilter, IOrderedFilter
{
    public StaffRights Permission { get; } = permission;

    /// <summary>After the feature check (order 0).</summary>
    public int Order => 10;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var access = context.HttpContext.RequestServices.GetRequiredService<StaffAccess>();
        if (!await access.HasAsync(Permission, context.HttpContext.RequestAborted))
        {
            context.Result = Refused(Permission);
            return;
        }

        await next();
    }

    public static ObjectResult Refused(StaffRights permission) => new(new ProblemDetails
    {
        Status = StatusCodes.Status403Forbidden,
        Title = "This account does not have the permission this needs.",
        Extensions =
        {
            ["code"] = ErrorCodes.PermissionDenied,
            ["permission"] = StaffPermissions.Info(permission).Key,
            ["message"] = StaffPermissions.Refusal(permission),
        },
    })
    {
        StatusCode = StatusCodes.Status403Forbidden,
        ContentTypes = { "application/problem+json" },
    };
}
