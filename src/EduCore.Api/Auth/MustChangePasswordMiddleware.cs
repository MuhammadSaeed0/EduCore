using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;

namespace EduCore.Api.Auth;

/// <summary>
/// Lets someone still using a temporary password reach an endpoint. Only for the one that replaces it.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AllowTemporaryPasswordAttribute : Attribute;

/// <summary>
/// Runs after <see cref="SignedInUserGuardMiddleware"/>. Whoever signed in with a password someone
/// else gave them (<see cref="EduCoreClaims.MustChangePassword"/>) chooses their own first: every
/// request, reads and downloads included, is refused with 403 <c>must_change_password</c>. What
/// visitors may use without signing in stays open (the page itself, the session, signing out), and so
/// does an endpoint with <see cref="AllowTemporaryPasswordAttribute"/>. It holds for every endpoint,
/// those added later included.
/// </summary>
public sealed class MustChangePasswordMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.User.HasClaim(claim => claim.Type == EduCoreClaims.MustChangePassword)
            && context.GetEndpoint() is { } endpoint
            && endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null
            && endpoint.Metadata.GetMetadata<AllowTemporaryPasswordAttribute>() is null)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Choose your own password first.",
                extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.MustChangePassword })
                .ExecuteAsync(context);
        }

        return next(context);
    }
}
