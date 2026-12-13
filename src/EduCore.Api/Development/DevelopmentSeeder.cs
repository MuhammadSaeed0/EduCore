using EduCore.Domain.Centres;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Api.Development;

/// <summary>
/// Adds fictional centres and *.localhost domains to an empty development database,
/// so tenant resolution can be tried in a browser. Runs only in the Development environment.
/// </summary>
internal static partial class DevelopmentSeeder
{
    public static async Task SeedAsync(IServiceProvider services, ILogger logger)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EduCoreDbContext>();

        if ((await db.Database.GetPendingMigrationsAsync()).Any())
        {
            LogPendingMigrations(logger);
            return;
        }

        if (await db.Centres.AnyAsync())
        {
            return;
        }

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
        LogSeeded(logger);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Development database has pending migrations; run 'dotnet ef database update'. Seeding skipped.")]
    private static partial void LogPendingMigrations(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded fictional development centres on alnoor.localhost, alnoor-eg.localhost, mostakbal.localhost and suspended.localhost.")]
    private static partial void LogSeeded(ILogger logger);
}
