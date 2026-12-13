using EduCore.Domain.Centres;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Api.Development;

/// <summary>
/// Adds fictional centres and *.localhost domains to an empty development database,
/// so tenant resolution can be tried in a browser. Runs only in the Development environment.
/// The accounts it creates use a well-known password and exist only in the local dev database.
/// </summary>
internal static partial class DevelopmentSeeder
{
    /// <summary>Shared password of the fictional development accounts. Never used outside Development.</summary>
    public const string DevPassword = "EduCore-dev-2026";

    public static async Task SeedAsync(IServiceProvider services, ILogger logger)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EduCoreDbContext>();

        if ((await db.Database.GetPendingMigrationsAsync()).Any())
        {
            LogPendingMigrations(logger);
            return;
        }

        if (!await db.Centres.AnyAsync())
        {
            await SeedCentresAsync(db);
            LogSeeded(logger);
        }

        if (!await db.Users.AnyAsync())
        {
            await SeedUsersAsync(db, scope.ServiceProvider.GetRequiredService<UserAccountService>(), logger);
        }
    }

    private static async Task SeedCentresAsync(EduCoreDbContext db)
    {

        db.Centres.AddRange(
            new Centre
            {
                Slug = "alnoor",
                Name = "سنتر النور (تجريبي)",
                Domains =
                [
                    new CentreDomain { HostName = "alnoor.localhost", IsPrimary = true },
                    new CentreDomain { HostName = "alnoor-eg.localhost" },
                ],
            },
            new Centre
            {
                Slug = "mostakbal",
                Name = "سنتر المستقبل (تجريبي)",
                Domains = [new CentreDomain { HostName = "mostakbal.localhost", IsPrimary = true }],
            },
            new Centre
            {
                Slug = "suspended",
                Name = "سنتر موقوف (تجريبي)",
                Status = CentreStatus.Suspended,
                Domains = [new CentreDomain { HostName = "suspended.localhost", IsPrimary = true }],
            });

        await db.SaveChangesAsync();
    }

    private static async Task SeedUsersAsync(EduCoreDbContext db, UserAccountService accounts, ILogger logger)
    {
        var centres = await db.Centres.AsNoTracking().ToDictionaryAsync(c => c.Slug, c => c.Id);

        var results = new List<AccountResult>
        {
            await accounts.CreatePlatformAdminAsync(new NewUser("مدير المنصة (تجريبي)", "admin@educore.test", null, DevPassword, Roles.PlatformAdmin)),
        };

        if (centres.TryGetValue("alnoor", out var alnoor))
        {
            results.Add(await accounts.CreateCentreUserAsync(alnoor, new NewUser("مدير النور (تجريبي)", "manager@alnoor.test", "01000000001", DevPassword, Roles.Manager)));
            results.Add(await accounts.CreateCentreUserAsync(alnoor, new NewUser("موظف النور (تجريبي)", null, "01000000002", DevPassword, Roles.Employee)));
        }

        if (centres.TryGetValue("mostakbal", out var mostakbal))
        {
            results.Add(await accounts.CreateCentreUserAsync(mostakbal, new NewUser("مدير المستقبل (تجريبي)", "manager@mostakbal.test", "01000000001", DevPassword, Roles.Manager)));
        }

        foreach (var failed in results.Where(r => !r.Succeeded))
        {
            var errors = string.Join("; ", failed.Errors);
            LogUserSeedFailed(logger, errors);
        }

        var seeded = results.Count(r => r.Succeeded);
        LogUsersSeeded(logger, seeded);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Development database has pending migrations; run 'dotnet ef database update'. Seeding skipped.")]
    private static partial void LogPendingMigrations(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded fictional development centres on alnoor.localhost, alnoor-eg.localhost, mostakbal.localhost and suspended.localhost.")]
    private static partial void LogSeeded(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded {Count} fictional development accounts (see README for sign-in details).")]
    private static partial void LogUsersSeeded(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A development account could not be seeded: {Errors}")]
    private static partial void LogUserSeedFailed(ILogger logger, string errors);
}
