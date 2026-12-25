using EduCore.Domain.Academics;
using EduCore.Domain.Centres;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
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

        foreach (var centre in await db.Centres.AsNoTracking().ToListAsync())
        {
            await SeedCentreDataAsync(services, centre, logger);
        }
    }

    /// <summary>
    /// Centre data is written through a context bound to that centre, exactly like a request
    /// on the centre's domain, so the tenant filter and stamping apply.
    /// </summary>
    private static async Task SeedCentreDataAsync(IServiceProvider services, Centre centre, ILogger logger)
    {
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContextSetter>().SetTenant(
            new TenantInfo(centre.Id, centre.Slug, centre.Name, centre.Currency, centre.Status, "development-seeder", null));
        var db = scope.ServiceProvider.GetRequiredService<EduCoreDbContext>();

        await CentreCatalogDefaults.ProvisionAsync(db);

        var label = centre.Slug switch
        {
            "alnoor" => "النور",
            "mostakbal" => "المستقبل",
            _ => null,
        };
        if (label is null || await db.Teachers.AnyAsync())
        {
            return;
        }

        var grade = await db.Grades.OrderByDescending(g => g.SortOrder).FirstAsync();
        var math = await db.Subjects.FirstAsync(s => s.Name == "الرياضيات");
        var physics = await db.Subjects.FirstAsync(s => s.Name == "الفيزياء");

        var teachers = new[]
        {
            new Teacher { FullName = $"أ. سامي عادل - {label} (تجريبي)", Phone = "01100000001" },
            new Teacher { FullName = $"أ. منى فؤاد - {label} (تجريبي)", Phone = "01100000002" },
        };
        var groups = new[]
        {
            new Group
            {
                Name = $"رياضيات ثالثة ثانوي - {label}", Subject = math, Grade = grade, Teacher = teachers[0], MonthlyFeePiasters = 30000,
                Schedules = [new GroupSchedule { Day = DayOfWeek.Saturday, StartTime = new TimeOnly(16, 0), EndTime = new TimeOnly(18, 0) }],
            },
            new Group
            {
                Name = $"فيزياء ثالثة ثانوي - {label}", Subject = physics, Grade = grade, Teacher = teachers[1], MonthlyFeePiasters = 35000,
                Schedules = [new GroupSchedule { Day = DayOfWeek.Monday, StartTime = new TimeOnly(17, 0), EndTime = new TimeOnly(19, 0) }],
            },
        };
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var students = Enumerable.Range(1, 5)
            .Select(i => new Student
            {
                FullName = $"طالب {i} - {label} (تجريبي)",
                Phone = $"0120000000{i}",
                Grade = grade,
                GuardianName = $"ولي أمر {i} (تجريبي)",
                GuardianPhone = $"0150000000{i}",
                GuardianRelation = "الأب",
                JoinedOn = today,
            })
            .ToList();

        db.Teachers.AddRange(teachers);
        db.Groups.AddRange(groups);
        db.Students.AddRange(students);
        db.Enrollments.AddRange(students.Select((s, i) => new Enrollment { Student = s, Group = groups[i % 2], EnrolledOn = today }));
        await db.SaveChangesAsync();
        LogCentreDataSeeded(logger, centre.Slug);
    }

    private static async Task SeedCentresAsync(EduCoreDbContext db)
    {

        db.Centres.AddRange(
            new Centre
            {
                Slug = "alnoor",
                Name = "سنتر النور (تجريبي)",
                PlanId = Plan.FullId,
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

        var admin = await accounts.CreatePlatformAdminAsync(new NewUser("مدير المنصة (تجريبي)", "admin@educore.test", null, DevPassword, Roles.PlatformAdmin));
        if (admin.Succeeded)
        {
            // The platform's owner: full access, and the only one who gives full access to others.
            await accounts.MakePlatformSuperAdminAsync(admin.User!);
            await accounts.MakePlatformOwnerAsync(admin.User!);
        }

        var results = new List<AccountResult>
        {
            admin,
            // A platform operator: manages centres but cannot change the platform's settings.
            await accounts.CreatePlatformAdminAsync(new NewUser("مشغل المنصة (تجريبي)", "operator@educore.test", null, DevPassword, Roles.PlatformAdmin)),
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded fictional teachers, groups and students for centre {Slug}.")]
    private static partial void LogCentreDataSeeded(ILogger logger, string slug);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A development account could not be seeded: {Errors}")]
    private static partial void LogUserSeedFailed(ILogger logger, string errors);
}
