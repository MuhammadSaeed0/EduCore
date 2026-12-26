using EduCore.Domain.Academics;
using EduCore.Domain.Attendance;
using EduCore.Domain.Billing;
using EduCore.Domain.Centres;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Infrastructure;

/// <summary>
/// Creates a throw-away SQL Server database (migrated with the real migrations), seeds
/// known centres and domains, and hosts the API in memory against it.
/// The server comes from EDUCORE_TEST_SQLSERVER, defaulting to the dedicated LocalDB instance.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    private const string DefaultServer = @"Server=(localdb)\EduCore;Trusted_Connection=True;TrustServerCertificate=True";

    private WebApplicationFactory<Program>? _factory;

    public string ConnectionString { get; }

    public const string PlatformHost = "admin.test";

    public TestCentres Centres { get; private set; } = null!;

    /// <summary>Stages a concurrent change just before one of the API's saves (see <see cref="SaveHook"/>).</summary>
    public SaveHook SaveHook { get; } = new();

    /// <summary>The seller's key the test site trusts for the offline copy's activation codes.</summary>
    public OfflineTestKey OfflineKey { get; } = new();

    public TestUsers Users { get; private set; } = null!;

    /// <summary>Sample rows of Alnoor (the centre under test in isolation tests).</summary>
    public CentreData Alnoor { get; private set; } = null!;

    /// <summary>Sample rows of Mostakbal (the "other" centre).</summary>
    public CentreData Mostakbal { get; private set; } = null!;

    public ApiFixture()
    {
        var server = Environment.GetEnvironmentVariable("EDUCORE_TEST_SQLSERVER");
        var builder = new SqlConnectionStringBuilder(string.IsNullOrWhiteSpace(server) ? DefaultServer : server)
        {
            InitialCatalog = $"EduCore_Test_{Guid.NewGuid():N}",
        };
        ConnectionString = builder.ConnectionString;
    }

    public WebApplicationFactory<Program> Factory => _factory
        ?? throw new InvalidOperationException("Fixture not initialised.");

    /// <summary>
    /// A context with no centre: global tables (centres, users) only; tenant tables read as empty.
    /// </summary>
    public EduCoreDbContext CreateDbContext() =>
        new(new DbContextOptionsBuilder<EduCoreDbContext>().UseSqlServer(ConnectionString).Options);

    /// <summary>A context bound to one centre, as a request on that centre's domain would be.</summary>
    public EduCoreDbContext CreateDbContext(Centre centre) =>
        new(new DbContextOptionsBuilder<EduCoreDbContext>().UseSqlServer(ConnectionString).Options, new FixedTenant(centre));

    /// <summary>
    /// Lets the accounts of a site (a centre's, or the platform's own) keep the passwords they were
    /// made with, as if each person had chosen theirs. For tests about something else, before signing in.
    /// </summary>
    public async Task KeepPasswordsAsync(string host)
    {
        await using var db = CreateDbContext();
        int? centreId = host == PlatformHost ? null : await db.CentreDomains.Where(d => d.HostName == host).Select(d => d.CentreId).SingleAsync();
        await db.Users.Where(u => u.CentreId == centreId && u.MustChangePassword)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.MustChangePassword, false));
    }

    public async Task InitializeAsync()
    {
        await using (var db = CreateDbContext())
        {
            await db.Database.MigrateAsync();
            Centres = await TestCentres.SeedAsync(db);
        }

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseEnvironment("Testing");
            web.UseSetting($"ConnectionStrings:{DependencyInjection.ConnectionStringName}", ConnectionString);
            web.UseSetting("Platform:Hosts:0", PlatformHost);
            // Sign-in throttling has its own test with a low limit; keep it out of the way elsewhere.
            web.UseSetting("Security:LoginAttemptsPerMinute", "10000");
            web.UseSetting("Security:ExportsPerHour", "10000");
            web.UseSetting("Security:ListExportsPerHour", "10000");
            web.UseSetting("Security:SharedReportsPerMinute", "10000");
            // The bell answers from the database each time; the minute it is kept has its own test.
            web.UseSetting("Alerts:CacheSeconds", "0");
            web.UseSetting("OfflineCopies:PublicKey:X", OfflineKey.X);
            web.UseSetting("OfflineCopies:PublicKey:Y", OfflineKey.Y);
            web.ConfigureTestServices(services =>
                services.ConfigureDbContext<EduCoreDbContext>(options => options.AddInterceptors(SaveHook)));
        });

        await using var scope = _factory.Services.CreateAsyncScope();
        Users = await TestUsers.SeedAsync(scope.ServiceProvider.GetRequiredService<UserAccountService>(), Centres);

        Alnoor = await CentreData.SeedAsync(CreateDbContext(Centres.Alnoor), "Alnoor", Users.AlnoorManager);
        Mostakbal = await CentreData.SeedAsync(CreateDbContext(Centres.Mostakbal), "Mostakbal", Users.MostakbalManager);
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        OfflineKey.Dispose();

        await using var db = CreateDbContext();
        await db.Database.EnsureDeletedAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<ApiFixture>
{
    public const string Name = "Api";
}

/// <summary>Known centres seeded into every test database.</summary>
public sealed record TestCentres(Centre Alnoor, Centre Mostakbal, Centre Suspended)
{
    public static async Task<TestCentres> SeedAsync(EduCoreDbContext db)
    {
        var alnoor = new Centre
        {
            Slug = "alnoor",
            Name = "Alnoor Centre",
            PlanId = Plan.FullId,
            Domains =
            [
                new CentreDomain { HostName = "alnoor.test", IsPrimary = true },
                new CentreDomain { HostName = "alnoor-eg.test" },
                new CentreDomain { HostName = "www.alnoor.test" },
            ],
        };
        var mostakbal = new Centre
        {
            Slug = "mostakbal",
            Name = "Mostakbal Centre",
            Domains = [new CentreDomain { HostName = "mostakbal.test", IsPrimary = true }],
        };
        var suspended = new Centre
        {
            Slug = "suspended",
            Name = "Suspended Centre",
            Status = CentreStatus.Suspended,
            Domains = [new CentreDomain { HostName = "suspended.test", IsPrimary = true }],
        };

        db.Centres.AddRange(alnoor, mostakbal, suspended);
        await db.SaveChangesAsync();
        return new TestCentres(alnoor, mostakbal, suspended);
    }
}

/// <summary>Known accounts seeded into every test database. All share <see cref="Password"/>.</summary>
public sealed record TestUsers(
    ApplicationUser PlatformAdmin,
    ApplicationUser AlnoorManager,
    ApplicationUser AlnoorEmployee,
    ApplicationUser MostakbalManager,
    ApplicationUser SuspendedManager)
{
    public const string Password = "Test-pass-123";

    public static async Task<TestUsers> SeedAsync(UserAccountService accounts, TestCentres centres)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(centres);

        var admin = Created(await accounts.CreatePlatformAdminAsync(new NewUser("Platform Admin", "admin@platform.test", null, Password, Roles.PlatformAdmin)));
        Assert.True(await accounts.MakePlatformSuperAdminAsync(admin));
        Assert.True(await accounts.MakePlatformOwnerAsync(admin));

        // A platform operator: a platform admin without the super admin permission.
        Created(await accounts.CreatePlatformAdminAsync(new NewUser("Platform Operator", "operator@platform.test", null, Password, Roles.PlatformAdmin)));

        return new TestUsers(
            admin,
            Created(await accounts.CreateCentreUserAsync(centres.Alnoor.Id, new NewUser("Alnoor Manager", "manager@alnoor.test", "01000000001", Password, Roles.Manager))),
            Created(await accounts.CreateCentreUserAsync(centres.Alnoor.Id, new NewUser("Alnoor Employee", null, "01000000002", Password, Roles.Employee))),
            // Same phone number as the Alnoor manager: phone numbers are unique per centre, not globally.
            Created(await accounts.CreateCentreUserAsync(centres.Mostakbal.Id, new NewUser("Mostakbal Manager", "manager@mostakbal.test", "01000000001", Password, Roles.Manager))),
            Created(await accounts.CreateCentreUserAsync(centres.Suspended.Id, new NewUser("Suspended Manager", "manager@suspended.test", null, Password, Roles.Manager))));
    }

    public static ApplicationUser Created(AccountResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        Assert.True(result.Succeeded, string.Join(", ", result.Errors));
        return result.User!;
    }
}

/// <summary>A tenant context fixed to one centre, for tests that use a context directly.</summary>
public sealed class FixedTenant(Centre centre) : ITenantContext
{
    public bool IsResolved => true;

    public bool IsPlatform => false;

    public TenantInfo Tenant { get; } = new(centre.Id, centre.Slug, centre.Name, centre.Currency, centre.Status, centre.Slug + ".test", null);

    public int CentreId => centre.Id;
}

/// <summary>No signed-in user (services used outside a request).</summary>
public sealed class NoActor : EduCore.Infrastructure.Auditing.ICurrentActor
{
    public EduCore.Infrastructure.Common.Actor? Actor => null;

    public bool OnPlatformSite => false;
}

/// <summary>
/// One teacher, group, student and active enrollment seeded into a centre, plus a session with
/// the student present, the September 2026 charge and a partial payment of it.
/// </summary>
public sealed record CentreData(
    int GradeId,
    int SubjectId,
    int TeacherId,
    int GroupId,
    int StudentId,
    int EnrollmentId,
    int SessionId,
    int ChargeId,
    int PaymentId)
{
    public static readonly DateOnly SessionDate = new(2026, 9, 5);
    public static readonly DateOnly ChargeMonth = new(2026, 9, 1);
    public const int FeePiasters = 25000;
    public const int PaidPiasters = 10000;

    public static async Task<CentreData> SeedAsync(EduCoreDbContext db, string label, ApplicationUser recorder)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(recorder);
        await using (db)
        {
            await CentreCatalogDefaults.ProvisionAsync(db);
            var grade = await db.Grades.OrderBy(g => g.SortOrder).FirstAsync();
            var subject = await db.Subjects.OrderBy(s => s.Name).FirstAsync();
            var teacher = new Teacher { FullName = $"{label} Teacher", Phone = "01100000001" };
            var group = new Group { Name = $"{label} Group", Subject = subject, Grade = grade, Teacher = teacher, MonthlyFeePiasters = FeePiasters };
            var student = new Student { FullName = $"{label} Student", Phone = "01200000001", Grade = grade, JoinedOn = new DateOnly(2026, 9, 1) };
            var enrollment = new Enrollment { Student = student, Group = group, EnrolledOn = new DateOnly(2026, 9, 1) };
            var session = new GroupSession
            {
                Group = group,
                Date = SessionDate,
                Records = [new AttendanceRecord { Student = student, Status = AttendanceStatus.Present }],
            };
            var charge = new MonthlyCharge
            {
                Student = student, Group = group, Month = ChargeMonth, AmountPiasters = FeePiasters, PaidPiasters = PaidPiasters,
            };
            var payment = new Payment
            {
                Student = student,
                ReceiptNumber = 1,
                AmountPiasters = PaidPiasters,
                PaidOn = new DateOnly(2026, 9, 3),
                RecordedByUserId = recorder.Id,
                RecordedByName = recorder.FullName,
                Allocations = [new PaymentAllocation { Charge = charge, AmountPiasters = PaidPiasters }],
            };
            db.AddRange(teacher, group, student, enrollment, session, charge, payment);
            await db.SaveChangesAsync();
            return new CentreData(grade.Id, subject.Id, teacher.Id, group.Id, student.Id, enrollment.Id, session.Id, charge.Id, payment.Id);
        }
    }
}
