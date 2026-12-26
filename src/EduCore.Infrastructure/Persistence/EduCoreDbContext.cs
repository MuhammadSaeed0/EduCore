using System.Reflection;
using EduCore.Domain.Auditing;
using EduCore.Domain.Branding;
using EduCore.Domain.Academics;
using EduCore.Domain.Attendance;
using EduCore.Domain.Billing;
using EduCore.Domain.Centres;
using EduCore.Domain.Exams;
using EduCore.Domain.Expenses;
using EduCore.Domain.Payroll;
using EduCore.Domain.Plans;
using EduCore.Domain.Common;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Persistence;

/// <summary>
/// The application database. Every <see cref="ITenantEntity"/> is filtered to the centre of the
/// current request (named query filter <see cref="TenantFilter"/>); without a resolved centre the
/// filter matches no rows. New tenant rows get their centre from the tenant context, never from input.
/// </summary>
public class EduCoreDbContext(DbContextOptions<EduCoreDbContext> options, ITenantContext? tenant = null)
    : IdentityDbContext<ApplicationUser, IdentityRole<int>, int>(options)
{
    /// <summary>Name of the query filter that scopes tenant tables. Do not replace or ignore it.</summary>
    public const string TenantFilter = "Tenant";

    private static readonly MethodInfo ApplyTenantFilterMethod =
        typeof(EduCoreDbContext).GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    /// <summary>
    /// The centre the filter matches, read on every query. Null (no centre resolved, e.g. the
    /// platform host or a background job) matches nothing.
    /// </summary>
    private int? CurrentCentreId => tenant is { IsResolved: true } ? tenant.CentreId : null;

    public DbSet<Centre> Centres => Set<Centre>();

    public DbSet<CentreDomain> CentreDomains => Set<CentreDomain>();

    public DbSet<Domain.Limits.CentreLimit> CentreLimits => Set<Domain.Limits.CentreLimit>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Grade> Grades => Set<Grade>();

    public DbSet<Subject> Subjects => Set<Subject>();

    public DbSet<Teacher> Teachers => Set<Teacher>();

    public DbSet<Group> Groups => Set<Group>();

    public DbSet<GroupSchedule> GroupSchedules => Set<GroupSchedule>();

    public DbSet<Student> Students => Set<Student>();

    public DbSet<ReportLink> ReportLinks => Set<ReportLink>();

    public DbSet<Enrollment> Enrollments => Set<Enrollment>();

    public DbSet<GroupSession> GroupSessions => Set<GroupSession>();

    public DbSet<SessionChange> SessionChanges => Set<SessionChange>();

    public DbSet<WaitingEntry> WaitingEntries => Set<WaitingEntry>();

    public DbSet<Domain.Alerts.AlertDismissal> AlertDismissals => Set<Domain.Alerts.AlertDismissal>();

    public DbSet<AttendanceRecord> AttendanceRecords => Set<AttendanceRecord>();

    public DbSet<MonthlyCharge> MonthlyCharges => Set<MonthlyCharge>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<PaymentAllocation> PaymentAllocations => Set<PaymentAllocation>();

    public DbSet<Refund> Refunds => Set<Refund>();

    public DbSet<ClosedMonth> ClosedMonths => Set<ClosedMonth>();

    public DbSet<GuardianReminder> GuardianReminders => Set<GuardianReminder>();

    public DbSet<GuardianReminderStudent> GuardianReminderStudents => Set<GuardianReminderStudent>();

    public DbSet<Plan> Plans => Set<Plan>();

    public DbSet<Domain.PlatformBilling.CentreSubscription> CentreSubscriptions => Set<Domain.PlatformBilling.CentreSubscription>();

    public DbSet<Domain.PlatformBilling.CentrePayment> CentrePayments => Set<Domain.PlatformBilling.CentrePayment>();

    public DbSet<Domain.PlatformBilling.PlatformBillingSettings> PlatformBillingSettings => Set<Domain.PlatformBilling.PlatformBillingSettings>();

    public DbSet<Domain.OfflineCopies.OfflineSigningKey> OfflineSigningKeys => Set<Domain.OfflineCopies.OfflineSigningKey>();

    public DbSet<Domain.OfflineCopies.OfflineCode> OfflineCodes => Set<Domain.OfflineCopies.OfflineCode>();

    public DbSet<Domain.OfflineCopies.OfflinePackage> OfflinePackages => Set<Domain.OfflineCopies.OfflinePackage>();

    public DbSet<PlanFeature> PlanFeatures => Set<PlanFeature>();

    public DbSet<CentreFeature> CentreFeatures => Set<CentreFeature>();

    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    public DbSet<CentreBranding> CentreBrandings => Set<CentreBranding>();

    public DbSet<CentreImage> CentreImages => Set<CentreImage>();


    public DbSet<PlatformBranding> PlatformBrandings => Set<PlatformBranding>();


    public DbSet<PlatformImage> PlatformImages => Set<PlatformImage>();

    public DbSet<Expense> Expenses => Set<Expense>();

    public DbSet<GroupPayRule> GroupPayRules => Set<GroupPayRule>();

    public DbSet<TeacherPayout> TeacherPayouts => Set<TeacherPayout>();

    public DbSet<Exam> Exams => Set<Exam>();

    public DbSet<ExamResult> ExamResults => Set<ExamResult>();

    public DbSet<StaffTitle> StaffTitles => Set<StaffTitle>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(EduCoreDbContext).Assembly);

        foreach (var entityType in builder.Model.GetEntityTypes().ToList())
        {
            if (typeof(ITenantEntity).IsAssignableFrom(entityType.ClrType))
            {
                ApplyTenantFilterMethod.MakeGenericMethod(entityType.ClrType).Invoke(this, [builder]);
            }
        }
    }

    private void ApplyTenantFilter<T>(ModelBuilder builder)
        where T : class, ITenantEntity =>
        builder.Entity<T>().HasQueryFilter(TenantFilter, e => e.CentreId == CurrentCentreId);

    /// <summary>
    /// Tries to give new students and groups their numbers. A race for the same number retries;
    /// each round at least one of the racing saves wins, so this covers a crowd of them.
    /// </summary>
    private const int NumberAttempts = 12;

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardAudit();
        StampTenant();
        StampTimestamps();
        for (var attempt = 1; ; attempt++)
        {
            NumberNewRows<Student>(attempt > 1);
            NumberNewRows<Group>(attempt > 1);
            try
            {
                return base.SaveChanges(acceptAllChangesOnSuccess);
            }
            catch (DbUpdateException exception) when (attempt < NumberAttempts && IsNumberRace(exception))
            {
            }
        }
    }

    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardAudit();
        StampTenant();
        StampTimestamps();
        for (var attempt = 1; ; attempt++)
        {
            NumberNewRows<Student>(attempt > 1);
            NumberNewRows<Group>(attempt > 1);
            try
            {
                return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            }
            catch (DbUpdateException exception) when (attempt < NumberAttempts && IsNumberRace(exception))
            {
                // Another request took the same number at the same moment: number again and retry,
                // after a short random pause so the racing saves spread out.
                await Task.Delay(Random.Shared.Next(5, 20 * attempt), cancellationToken);
            }
        }
    }

    /// <summary>
    /// New students and groups take the next numbers of their centre (the first is 1). With
    /// <paramref name="again"/>, rows numbered in a failed save are numbered afresh.
    /// </summary>
    private void NumberNewRows<T>(bool again)
        where T : class, INumberedEntity
    {
        var added = ChangeTracker.Entries<T>()
            .Where(e => e.State == EntityState.Added && (again || e.Entity.Number == 0))
            .Select(e => e.Entity)
            .ToList();
        foreach (var centre in added.GroupBy(e => e.CentreId))
        {
            var next = Set<T>().Where(e => e.CentreId == centre.Key).Max(e => (int?)e.Number) ?? 0;
            foreach (var row in centre)
            {
                row.Number = ++next;
            }
        }
    }

    private static bool IsNumberRace(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 } sql
        && (sql.Message.Contains("IX_Students_CentreId_Number", StringComparison.Ordinal)
            || sql.Message.Contains("IX_Groups_CentreId_Number", StringComparison.Ordinal));

    /// <summary>The audit trail is append-only: entries can be added, never changed or deleted.</summary>
    private void GuardAudit()
    {
        foreach (var entry in ChangeTracker.Entries<AuditEntry>())
        {
            if (entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("Audit entries cannot be changed or deleted.");
            }

            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAtUtc = DateTime.UtcNow;
            }
        }
    }

    /// <summary>
    /// New tenant rows take the current centre; existing rows may only be changed or deleted by
    /// their own centre, and never moved to another one.
    /// </summary>
    private void StampTenant()
    {
        foreach (var entry in ChangeTracker.Entries<ITenantEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CentreId = CurrentCentreId
                        ?? throw new InvalidOperationException("Cannot add centre data without a resolved centre.");
                    break;

                case EntityState.Modified or EntityState.Deleted:
                    var property = entry.Property(e => e.CentreId);
                    if (CurrentCentreId is not { } centreId
                        || property.OriginalValue != centreId
                        || property.CurrentValue != centreId)
                    {
                        throw new InvalidOperationException("Centre data can only be changed by its own centre.");
                    }

                    break;
            }
        }
    }

    private void StampTimestamps()
    {
        var now = DateTime.UtcNow;

        foreach (var entry in ChangeTracker.Entries<ITenantEntity>())
        {
            if (entry.State == EntityState.Added && entry.Metadata.FindProperty("CreatedAtUtc") is not null)
            {
                entry.Property("CreatedAtUtc").CurrentValue = now;
            }
            else if (entry.State == EntityState.Modified && entry.Metadata.FindProperty("UpdatedAtUtc") is not null)
            {
                entry.Property("UpdatedAtUtc").CurrentValue = now;
            }
        }

        foreach (var entry in ChangeTracker.Entries<Centre>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAtUtc = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAtUtc = now;
            }
        }

        foreach (var entry in ChangeTracker.Entries<CentreDomain>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                entry.Entity.HostName = CentreDomain.Normalize(entry.Entity.HostName);
            }

            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAtUtc = now;
            }
        }

        foreach (var entry in ChangeTracker.Entries<ApplicationUser>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAtUtc = now;
            }
        }
    }
}
