using EduCore.Domain.Centres;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Persistence;
using EduCore.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace EduCore.Tests.Deployment;

/// <summary>
/// The migration that splits the plans anew runs on databases that already hold centres: those keep
/// every feature they had and get no plan limits, on any plan. Its own database, since the shared one
/// is migrated before its centres are made.
/// </summary>
public sealed class EarlyCentreMigrationTests : IAsyncLifetime
{
    private const string Before = "20261226153405_StandardPlan";

    /// <summary>What every plan had before the split.</summary>
    private static readonly string[] BasicBefore =
        [FeatureKeys.Attendance, FeatureKeys.Billing, FeatureKeys.MonthlyReport, FeatureKeys.AuditLog, FeatureKeys.ThemeSwitcher];

    /// <summary>What every centre had before the split without its being a feature.</summary>
    private static readonly string[] CoreBefore =
        [FeatureKeys.TeacherAccounts, FeatureKeys.ReportLink, FeatureKeys.Alerts, FeatureKeys.Trend, FeatureKeys.WaitingList, FeatureKeys.CentreLook];

    private readonly string connectionString;

    public EarlyCentreMigrationTests()
    {
        var server = Environment.GetEnvironmentVariable("EDUCORE_TEST_SQLSERVER");
        connectionString = new SqlConnectionStringBuilder(string.IsNullOrWhiteSpace(server)
            ? @"Server=(localdb)\EduCore;Trusted_Connection=True;TrustServerCertificate=True" : server)
        {
            InitialCatalog = $"EduCore_Test_{Guid.NewGuid():N}",
        }.ConnectionString;
    }

    private DbContextOptions<EduCoreDbContext> Options =>
        new DbContextOptionsBuilder<EduCoreDbContext>().UseSqlServer(connectionString).Options;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await using var db = new EduCoreDbContext(Options);
        await db.Database.EnsureDeletedAsync();
    }

    private async Task<CentreFeatures> FeaturesAsync(Centre centre)
    {
        var tenant = new FixedTenant(centre);
        await using var db = new EduCoreDbContext(Options, tenant);
        return (await new FeatureService(db, tenant, new AuditLog(db, tenant, new NoActor())).ListAsync()).Value!;
    }

    private async Task<IReadOnlyList<LimitState>> LimitsAsync(Centre centre)
    {
        var tenant = new FixedTenant(centre);
        await using var db = new EduCoreDbContext(Options, tenant);
        return await new LimitService(db, tenant, new AuditLog(db, tenant, new NoActor())).ListAsync();
    }

    [Fact]
    public async Task Centres_from_before_the_split_keep_their_features_and_have_no_plan_limits()
    {
        await using (var db = new EduCoreDbContext(Options))
        {
            await db.GetService<IMigrator>().MigrateAsync(Before);
            foreach (var planId in new[] { Plan.BasicId, Plan.StandardId, Plan.FullId })
            {
                await db.Database.ExecuteSqlAsync(
                    $"INSERT INTO Centres (Slug, Name, Currency, Status, PlanId, CreatedAtUtc) VALUES ({"early" + planId}, {"Early"}, {"EGP"}, {"Active"}, {planId}, SYSUTCDATETIME())");
            }

            await db.Database.MigrateAsync();
        }

        await using var after = new EduCoreDbContext(Options);
        var added = new[] { Plan.BasicId, Plan.StandardId, Plan.FullId }
            .Select(planId => new Centre { Slug = "new" + planId, Name = "New", PlanId = planId }).ToList();
        after.Centres.AddRange(added);
        await after.SaveChangesAsync();

        foreach (var planId in new[] { Plan.BasicId, Plan.StandardId, Plan.FullId })
        {
            var early = await after.Centres.AsNoTracking().SingleAsync(c => c.Slug == "early" + planId);
            Assert.True(early.IsEarlyCentre);
            var features = (await FeaturesAsync(early)).Features;
            Assert.All(BasicBefore.Concat(CoreBefore), key => Assert.True(features.Single(f => f.Key == key).InPlan, $"{key} on {planId}"));
            // On as they were; the design switcher waits for the platform, as before.
            Assert.All(BasicBefore.Concat(CoreBefore).Except([FeatureKeys.ThemeSwitcher]),
                key => Assert.True(features.Single(f => f.Key == key).IsEnabled, $"{key} on {planId}"));
            // The features the plan never had are still outside it.
            Assert.Equal(planId != Plan.BasicId, features.Single(f => f.Key == FeatureKeys.Exams).InPlan);
            Assert.Equal(planId == Plan.FullId, features.Single(f => f.Key == FeatureKeys.TeacherPayroll).InPlan);
            Assert.All(await LimitsAsync(early), l => Assert.True(l.IsUnlimited, l.Key));

            // A centre made afterwards is on the new split, with its plan's limits.
            var fresh = added.Single(c => c.PlanId == planId);
            Assert.False(fresh.IsEarlyCentre);
            Assert.Equal(planId == Plan.FullId, (await FeaturesAsync(fresh)).Features.Single(f => f.Key == FeatureKeys.AuditLog).InPlan);
            Assert.False((await LimitsAsync(fresh)).Single(l => l.Key == LimitKeys.Students).IsUnlimited);
        }
    }

    // A centre from before keeps what it had when the platform moves it to another plan.
    [Fact]
    public async Task An_early_centre_keeps_its_old_features_on_a_smaller_plan()
    {
        await using var db = new EduCoreDbContext(Options);
        await db.Database.MigrateAsync();
        var centre = new Centre { Slug = "early", Name = "Early", PlanId = Plan.FullId, IsEarlyCentre = true };
        db.Centres.Add(centre);
        await db.SaveChangesAsync();
        centre.PlanId = Plan.BasicId;
        await db.SaveChangesAsync();

        var features = (await FeaturesAsync(centre)).Features;
        Assert.All(BasicBefore.Concat(CoreBefore), key => Assert.True(features.Single(f => f.Key == key).InPlan, key));
        Assert.False(features.Single(f => f.Key == FeatureKeys.Exams).InPlan);
        Assert.True((await LimitsAsync(centre)).Single(l => l.Key == LimitKeys.Students).IsUnlimited);
    }
}
