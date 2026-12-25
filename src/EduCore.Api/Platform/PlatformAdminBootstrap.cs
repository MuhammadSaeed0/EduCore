using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Api.Platform;

/// <summary>
/// Creates the first platform administrator of a new installation from configuration
/// (<c>Bootstrap:PlatformAdmin:FullName</c>, <c>:Email</c>, <c>:Password</c>, normally environment
/// variables set on the host). It does nothing once any platform administrator exists, so the
/// settings can stay until they are removed; the password should be changed after the first
/// sign-in. The password is never logged.
/// </summary>
internal static partial class PlatformAdminBootstrap
{
    public const string Section = "Bootstrap:PlatformAdmin";

    public static async Task RunAsync(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        var section = configuration.GetSection(Section);
        var email = section["Email"];
        var password = section["Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
        {
            return;
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EduCoreDbContext>();
        if ((await db.Database.GetPendingMigrationsAsync()).Any())
        {
            LogPendingMigrations(logger);
            return;
        }

        if (await db.Users.AnyAsync(u => u.CentreId == null))
        {
            LogAlreadyExists(logger);
            return;
        }

        var fullName = string.IsNullOrWhiteSpace(section["FullName"]) ? "مدير المنصة" : section["FullName"]!;
        var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
        var result = await accounts.CreatePlatformAdminAsync(new NewUser(fullName, email.Trim(), null, password, Roles.PlatformAdmin));
        if (result.Succeeded)
        {
            // The first platform administrator owns the platform: its settings and its accounts.
            await accounts.MakePlatformSuperAdminAsync(result.User!);
            await accounts.MakePlatformOwnerAsync(result.User!);
            LogCreated(logger, email.Trim());
        }
        else
        {
            LogFailed(logger, string.Join(", ", result.Errors));
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Platform administrator bootstrap skipped: the database has pending migrations.")]
    private static partial void LogPendingMigrations(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Platform administrator bootstrap skipped: one already exists. The Bootstrap:PlatformAdmin settings can be removed.")]
    private static partial void LogAlreadyExists(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Created the first platform administrator {Email}. Remove the Bootstrap:PlatformAdmin settings and change the password after signing in.")]
    private static partial void LogCreated(ILogger logger, string email);

    [LoggerMessage(Level = LogLevel.Error, Message = "Platform administrator bootstrap failed: {Errors}")]
    private static partial void LogFailed(ILogger logger, string errors);
}
