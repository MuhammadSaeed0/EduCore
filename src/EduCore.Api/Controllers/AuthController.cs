using System.Security.Claims;
using EduCore.Api.Auth;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EduCore.Api.Controllers;

public sealed record LoginRequest(string? Login, string? Password);

/// <param name="Permissions">What the person may do (keys of <see cref="StaffPermissions"/>): every key for a
/// manager, none on the platform. For the menu and buttons only; the server checks each request.</param>
/// <param name="ManagerLevel">For a centre manager: owner, master or manager; null for everyone else.</param>
/// <param name="PlatformLevel">For a platform account: owner, full, centres or viewer (<see cref="PlatformLevels"/>);
/// null for everyone else. For the menu and buttons only; the server checks each request.</param>
/// <param name="MustChangePassword">Signed in with a password someone else gave them: until they choose their own,
/// the server refuses everything else (<see cref="MustChangePasswordMiddleware"/>).</param>
public sealed record CurrentUserResponse(
    int Id, string FullName, string? Email, string? Phone, IReadOnlyList<string> Roles, bool IsPlatformAdmin, IReadOnlyList<string> Permissions,
    string? ManagerLevel = null, string? PlatformLevel = null, bool MustChangePassword = false);

public sealed record SessionResponse(bool Authenticated, CurrentUserResponse? User);

public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    UserAccountService accounts,
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IPasswordHasher<ApplicationUser> passwordHasher,
    IAntiforgery antiforgery,
    ITenantContext tenant,
    AuditLog audit) : ControllerBase
{
    private const int MaxLoginLength = 256;
    private const int MaxPasswordLength = 128;

    // Hash used to spend the same time on unknown users as on known ones.
    private static string? s_dummyHash;

    /// <summary>
    /// Current sign-in state. Also issues the XSRF-TOKEN cookie that the client echoes in the
    /// X-XSRF-TOKEN header on every unsafe request (including sign-in).
    /// </summary>
    [HttpGet("session")]
    [AllowAnonymous]
    public async Task<SessionResponse> Session()
    {
        IssueXsrfCookie();
        if (User.Identity?.IsAuthenticated != true || await userManager.GetUserAsync(User) is not { } user)
        {
            return new SessionResponse(false, null);
        }

        return new SessionResponse(true, await ToResponseAsync(user));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [AllowReadOnlyAccounts]
    [EnableRateLimiting(AuthSetup.LoginRateLimitPolicy)]
    public async Task<ActionResult<CurrentUserResponse>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var login = request.Login?.Trim() ?? "";
        var password = request.Password ?? "";

        if (login.Length == 0 || login.Length > MaxLoginLength || password.Length == 0 || password.Length > MaxPasswordLength)
        {
            return InvalidCredentials();
        }

        // Centre domains sign in that centre's staff; platform hosts sign in platform admins only.
        int? centreId = tenant.IsPlatform ? null : tenant.CentreId;
        var user = await accounts.FindForLoginAsync(centreId, login, cancellationToken);

        if (user is null)
        {
            s_dummyHash ??= passwordHasher.HashPassword(new ApplicationUser(), Guid.NewGuid().ToString());
            passwordHasher.VerifyHashedPassword(new ApplicationUser(), s_dummyHash, password);
            return InvalidCredentials();
        }

        var result = await signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (!result.Succeeded)
        {
            // Wrong password, locked out and deactivated all look the same to the caller.
            return InvalidCredentials();
        }

        var principal = await signInManager.CreateUserPrincipalAsync(user);
        await HttpContext.SignInAsync(IdentityConstants.ApplicationScheme, principal);

        // The antiforgery token is bound to the user, so issue a new one for the signed-in identity.
        HttpContext.User = principal;
        IssueXsrfCookie();

        return await ToResponseAsync(user);
    }

    [HttpPost("logout")]
    [AllowAnonymous]
    [AllowReadOnlyAccounts]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
        IssueXsrfCookie();
        return NoContent();
    }

    /// <summary>
    /// Changes the signed-in user's own password. The security stamp changes with it, so other
    /// sessions of the user end at their next check (SecurityStampValidatorOptions); this one is
    /// signed in again and stays open. A temporary password is replaced here before anything else.
    /// </summary>
    [HttpPost("password")]
    [AllowTemporaryPassword]
    [AllowReadOnlyAccounts]
    [EnableRateLimiting(AuthSetup.LoginRateLimitPolicy)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Unauthorized();
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(request.CurrentPassword) || request.CurrentPassword.Length > MaxPasswordLength)
        {
            errors["currentPassword"] = [string.IsNullOrEmpty(request.CurrentPassword) ? "required" : "wrong_password"];
        }

        if (string.IsNullOrEmpty(request.NewPassword))
        {
            errors["newPassword"] = ["required"];
        }
        else if (request.NewPassword.Length > MaxPasswordLength)
        {
            errors["newPassword"] = ["too_long"];
        }

        if (errors.Count == 0 && string.Equals(request.CurrentPassword, request.NewPassword, StringComparison.Ordinal))
        {
            var (field, code) = await userManager.CheckPasswordAsync(user, request.CurrentPassword!)
                ? ("newPassword", ErrorCodes.SamePassword)
                : ("currentPassword", "wrong_password");
            errors[field] = [code];
        }

        if (errors.Count == 0)
        {
            // Saved together with the new password, and put back when that is refused.
            var mustChange = user.MustChangePassword;
            user.MustChangePassword = false;
            var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword!, request.NewPassword!);
            if (result.Succeeded)
            {
                var principal = await signInManager.CreateUserPrincipalAsync(user);
                await HttpContext.SignInAsync(IdentityConstants.ApplicationScheme, principal);
                HttpContext.User = principal;
                IssueXsrfCookie();
                await audit.RecordNowAsync(AuditActions.PasswordChanged, "user", user.Id, new { user.FullName }, HttpContext.RequestAborted);
                return NoContent();
            }

            user.MustChangePassword = mustChange;
            if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.PasswordMismatch)))
            {
                errors["currentPassword"] = ["wrong_password"];
            }
            else
            {
                errors["newPassword"] = ["weak_password"];
            }
        }

        return BadRequest(new ValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "One or more values are invalid.",
        });
    }

    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserResponse>> Me()
    {
        var user = await userManager.GetUserAsync(User);
        return user is null ? Unauthorized() : await ToResponseAsync(user);
    }

    private async Task<CurrentUserResponse> ToResponseAsync(ApplicationUser user)
    {
        var roles = await userManager.GetRolesAsync(user);
        var permissions = user.IsPlatformAdmin || user.IsTeacherAccount ? StaffRights.None
            : roles.Contains(Roles.Manager) ? StaffPermissions.Everything
            : user.Permissions;
        var level = !user.IsPlatformAdmin && roles.Contains(Roles.Manager) ? ManagerLevels.Key(user.ManagerLevel) : null;
        var platformLevel = user.IsPlatformAdmin ? PlatformLevels.Of(user.ManagerLevel, roles) : null;
        return new(
            user.Id, user.FullName, user.Email, user.PhoneNumber, [.. roles], user.IsPlatformAdmin, StaffPermissions.Keys(permissions),
            level, platformLevel, user.MustChangePassword);
    }

    private ObjectResult InvalidCredentials() => Problem(
        statusCode: StatusCodes.Status401Unauthorized,
        title: "Invalid sign-in details.",
        extensions: new Dictionary<string, object?> { ["code"] = "invalid_credentials" });

    private void IssueXsrfCookie()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        Response.Cookies.Append(AuthSetup.XsrfCookieName, tokens.RequestToken ?? "", new CookieOptions
        {
            HttpOnly = false, // Read by the Angular client and sent back as a header.
            SameSite = SameSiteMode.Strict,
            Secure = Request.IsHttps,
            Path = "/",
        });
    }
}
