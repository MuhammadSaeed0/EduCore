using System.Security.Claims;
using EduCore.Api.Auth;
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

public sealed record CurrentUserResponse(int Id, string FullName, string? Email, string? Phone, IReadOnlyList<string> Roles, bool IsPlatformAdmin);

public sealed record SessionResponse(bool Authenticated, CurrentUserResponse? User);

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    UserAccountService accounts,
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IPasswordHasher<ApplicationUser> passwordHasher,
    IAntiforgery antiforgery,
    ITenantContext tenant) : ControllerBase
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
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
        HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity());
        IssueXsrfCookie();
        return NoContent();
    }

    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserResponse>> Me()
    {
        var user = await userManager.GetUserAsync(User);
        return user is null ? Unauthorized() : await ToResponseAsync(user);
    }

    private async Task<CurrentUserResponse> ToResponseAsync(ApplicationUser user) => new(
        user.Id,
        user.FullName,
        user.Email,
        user.PhoneNumber,
        [.. await userManager.GetRolesAsync(user)],
        user.IsPlatformAdmin);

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
