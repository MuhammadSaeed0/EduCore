using System.Threading.RateLimiting;
using EduCore.Infrastructure;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Auth;

public sealed class PlatformOptions
{
    public const string Section = "Platform";

    /// <summary>
    /// Host names that serve the platform administration site instead of a centre.
    /// Empty by default, which means platform administrators cannot sign in anywhere.
    /// </summary>
    public IList<string> Hosts { get; } = [];
}

public sealed class SecurityOptions
{
    public const string Section = "Security";

    /// <summary>Sign-in attempts allowed per client IP and host per minute.</summary>
    public int LoginAttemptsPerMinute { get; set; } = 10;

    /// <summary>Data downloads (centre exports, platform backups) allowed per user and host per hour.</summary>
    public int ExportsPerHour { get; set; } = 5;

    /// <summary>List exports to Excel each user may make in an hour, all lists together.</summary>
    public int ListExportsPerHour { get; set; } = 60;

    /// <summary>
    /// Requests for report links (the page and its data) allowed per client IP and host per minute.
    /// Mobile networks put many guardians behind one address, so it is wider than sign-in's.
    /// </summary>
    public int SharedReportsPerMinute { get; set; } = 120;
}

public static class AuthSetup
{
    public const string LoginRateLimitPolicy = "login";
    public const string ExportRateLimitPolicy = "export";
    public const string ListExportRateLimitPolicy = "list-export";
    public const string SharedReportRateLimitPolicy = "shared-report";
    public const string XsrfCookieName = "XSRF-TOKEN";
    public const string XsrfHeaderName = "X-XSRF-TOKEN";

    public static IServiceCollection AddEduCoreAuth(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.Configure<PlatformOptions>(configuration.GetSection(PlatformOptions.Section));
        services.Configure<SecurityOptions>(configuration.GetSection(SecurityOptions.Section));
        services.AddHttpContextAccessor();
        services.AddScoped<EduCore.Infrastructure.Auditing.ICurrentActor, HttpCurrentActor>();
        services.AddSingleton(sp => new PlatformHosts(
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PlatformOptions>>().Value.Hosts));

        services.AddIdentity<ApplicationUser, IdentityRole<int>>(options =>
            {
                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

                // Uniqueness of e-mail and phone is per centre, enforced by EduCore (see UserAccountService).
                options.User.RequireUniqueEmail = false;
                options.SignIn.RequireConfirmedAccount = false;
            })
            .AddEduCoreStores()
            .AddSignInManager<EduCoreSignInManager>()
            .AddDefaultTokenProviders();

        var secure = environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = "EduCore.Auth";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = secure;
            options.ExpireTimeSpan = TimeSpan.FromHours(12);
            options.SlidingExpiration = true;

            // API clients get status codes, never redirects to a login page.
            options.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
            options.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
        });

        // How quickly a password change or deactivation (which rotates the security stamp) ends other sessions.
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(2));

        services.AddAntiforgery(options =>
        {
            options.HeaderName = XsrfHeaderName;
            options.Cookie.Name = "EduCore.Antiforgery";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = secure;
        });

        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            // Every endpoint requires a signed-in user unless it is explicitly [AllowAnonymous].
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginRateLimitPolicy, context =>
            {
                var limit = context.RequestServices
                    .GetRequiredService<Microsoft.Extensions.Options.IOptions<SecurityOptions>>().Value.LoginAttemptsPerMinute;
                var key = $"{context.Connection.RemoteIpAddress}|{context.Request.Host.Host}";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
            options.AddPolicy(SharedReportRateLimitPolicy, context =>
            {
                var limit = context.RequestServices
                    .GetRequiredService<Microsoft.Extensions.Options.IOptions<SecurityOptions>>().Value.SharedReportsPerMinute;
                var key = $"{context.Connection.RemoteIpAddress}|{context.Request.Host.Host}";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
            });
            // Each download reads a whole centre (or the whole database): a few an hour is plenty.
            options.AddPolicy(ExportRateLimitPolicy, context =>
            {
                var limit = context.RequestServices
                    .GetRequiredService<Microsoft.Extensions.Options.IOptions<SecurityOptions>>().Value.ExportsPerHour;
                var user = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "";
                var key = $"{user}|{context.Request.Host.Host}";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limit,
                    Window = TimeSpan.FromHours(1),
                    QueueLimit = 0,
                });
            });
            // A list export reads up to the export cap of rows: generous for real work, not unlimited.
            options.AddPolicy(ListExportRateLimitPolicy, context =>
            {
                var limit = context.RequestServices
                    .GetRequiredService<Microsoft.Extensions.Options.IOptions<SecurityOptions>>().Value.ListExportsPerHour;
                var user = context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "";
                var key = $"{user}|{context.Request.Host.Host}";
                return RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limit,
                    Window = TimeSpan.FromHours(1),
                    QueueLimit = 0,
                });
            });
        });

        return services;
    }

    /// <summary>Validates the antiforgery token on every unsafe (non-GET) MVC request.</summary>
    public static MvcOptions AddAntiforgeryValidation(this MvcOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Filters.Add<AntiforgeryValidationFilter>();
        return options;
    }
}
