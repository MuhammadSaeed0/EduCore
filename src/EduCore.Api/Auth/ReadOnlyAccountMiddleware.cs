using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;

namespace EduCore.Api.Auth;

/// <summary>
/// Lets view-only accounts (<see cref="Roles.PlatformViewer"/>) change their own sign-in (signing in
/// and out, their own password) on an endpoint that would otherwise refuse them.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
public sealed class AllowReadOnlyAccountsAttribute : Attribute;

/// <summary>
/// Runs after <see cref="SignedInUserGuardMiddleware"/>. A view-only account sees what it may see
/// and changes nothing: every request that is not a read (GET, HEAD or OPTIONS) is refused
/// with 403 <c>read_only</c>, unless its endpoint carries <see cref="AllowReadOnlyAccountsAttribute"/>.
/// It holds for every endpoint, those added later included, whatever their own authorization says.
/// </summary>
public sealed class ReadOnlyAccountMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var request = context.Request;
        if (context.User.IsInRole(Roles.PlatformViewer)
            && !HttpMethods.IsGet(request.Method)
            && !HttpMethods.IsHead(request.Method)
            && !HttpMethods.IsOptions(request.Method)
            && context.GetEndpoint()?.Metadata.GetMetadata<AllowReadOnlyAccountsAttribute>() is null)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "This account can only view.",
                extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.ReadOnly })
                .ExecuteAsync(context);
        }

        return next(context);
    }
}
