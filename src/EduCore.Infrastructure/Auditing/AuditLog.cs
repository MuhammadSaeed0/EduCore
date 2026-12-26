using System.Text.Json;
using EduCore.Domain.Auditing;
using EduCore.Domain.Centres;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Auditing;

/// <summary>The signed-in user, for services that do not receive one. Null outside a request.</summary>
public interface ICurrentActor
{
    Actor? Actor { get; }

    /// <summary>Whether the request came to the platform site (even when the work runs in a scope bound to a centre).</summary>
    bool OnPlatformSite { get; }
}

/// <summary>Action names: "{area}.{what}". The area is what the trail can be filtered by.</summary>
public static class AuditActions
{
    public const string PaymentCreated = "payments.created";
    public const string PaymentVoided = "payments.voided";
    public const string PaymentRefunded = "payments.refunded";
    public const string PaymentReminderSent = "payments.reminder_sent";
    public const string ReminderTemplateSet = "settings.reminder_template_set";
    public const string ExpenseCreated = "expenses.created";
    public const string ExpenseVoided = "expenses.voided";
    public const string PayRuleSet = "payroll.rule_set";
    public const string PayRuleChangeCancelled = "payroll.rule_change_cancelled";
    public const string PayoutCreated = "payroll.payout_created";
    public const string PayoutVoided = "payroll.payout_voided";
    public const string ExamCreated = "exams.created";
    public const string ExamUpdated = "exams.updated";
    public const string ExamDeleted = "exams.deleted";
    public const string ExamResultsSaved = "exams.results_saved";
    public const string ChargesGenerated = "charges.generated";
    public const string ChargeDiscountSet = "charges.discount_set";
    public const string SiblingDiscountSet = "charges.sibling_discount_set";
    public const string SiblingDiscountStudentSet = "charges.sibling_discount_student_set";
    public const string AlertSettingsSet = "alerts.settings_set";
    public const string MonthClosed = "books.month_closed";
    public const string MonthReopened = "books.month_reopened";
    public const string StudentCreated = "students.student_created";
    public const string StudentUpdated = "students.student_updated";
    public const string StudentArchived = "students.student_archived";
    public const string StudentRestored = "students.student_restored";
    public const string StudentsImported = "students.students_imported";
    public const string TeacherCreated = "students.teacher_created";
    public const string GroupCreated = "students.group_created";
    public const string GroupArchived = "students.group_archived";
    public const string GroupRestored = "students.group_restored";
    public const string Enrolled = "students.enrolled";
    public const string EnrollmentEnded = "students.enrollment_ended";
    public const string WaitingAdded = "students.waiting_added";
    public const string WaitingRemoved = "students.waiting_removed";
    public const string AttendanceSaved = "students.attendance_saved";
    public const string AttendanceScanned = "students.attendance_scanned";
    public const string SessionCancelled = "students.session_cancelled";
    public const string SessionMakeUpAdded = "students.session_make_up_added";
    public const string SessionChangeUndone = "students.session_change_undone";
    public const string AbsenceReminderSent = "students.absence_reminder_sent";
    public const string ReportLinkCreated = "students.report_link_created";
    public const string ReportLinkRevoked = "students.report_link_revoked";
    public const string FeatureSet = "settings.feature_set";
    public const string PasswordChanged = "settings.password_changed";
    public const string BrandingSet = "settings.branding_set";
    public const string LogoSet = "settings.logo_set";
    public const string LogoRemoved = "settings.logo_removed";
    public const string LoginImageSet = "settings.login_image_set";
    public const string LoginImageRemoved = "settings.login_image_removed";
    public const string StaffAdded = "settings.staff_added";
    public const string StaffUpdated = "settings.staff_updated";
    public const string StaffRemoved = "settings.staff_removed";
    public const string StaffRoleSet = "settings.staff_role_set";
    public const string StaffDeactivated = "settings.staff_deactivated";
    public const string StaffReactivated = "settings.staff_reactivated";
    public const string StaffPasswordSet = "settings.staff_password_set";
    public const string StaffPermissionsSet = "settings.staff_permissions_set";
    public const string StaffMasterSet = "settings.staff_master_set";
    public const string StaffTitleSet = "settings.staff_title_set";
    public const string StaffTitleAdded = "settings.staff_title_added";
    public const string StaffTitleUpdated = "settings.staff_title_updated";
    public const string StaffTitleRemoved = "settings.staff_title_removed";
    public const string TeacherAccountAdded = "settings.teacher_account_added";
    public const string TeacherAccountRemoved = "settings.teacher_account_removed";
    public const string TeacherAccountDeactivated = "settings.teacher_account_deactivated";
    public const string TeacherAccountReactivated = "settings.teacher_account_reactivated";
    public const string TeacherAccountPasswordSet = "settings.teacher_account_password_set";
    public const string TeacherAccountPhonesSet = "settings.teacher_account_phones_set";
    public const string DataExported = "settings.data_exported";
    public const string ListExported = "settings.list_exported";
    public const string CentreCreated = "platform.centre_created";
    public const string CentreUpdated = "platform.centre_updated";
    public const string CentreStatusSet = "platform.status_set";
    public const string CentrePlanSet = "platform.plan_set";
    public const string DomainAdded = "platform.domain_added";
    public const string DomainRemoved = "platform.domain_removed";
    public const string DomainPrimarySet = "platform.domain_primary_set";
    public const string ManagerAdded = "platform.manager_added";
    public const string ManagerUpdated = "platform.manager_updated";
    public const string ManagerPasswordSet = "platform.manager_password_set";
    public const string ManagerDeactivated = "platform.manager_deactivated";
    public const string ManagerReactivated = "platform.manager_reactivated";
    public const string ManagerRemoved = "platform.manager_removed";
    public const string ManagerOwnerSet = "platform.manager_owner_set";
    public const string LimitSet = "platform.limit_set";
    public const string BackupTaken = "platform.backup_taken";

    /// <summary>The platform's own accounts (no centre): recorded in the platform's trail.</summary>
    public const string AccountAdded = "platform.account_added";
    public const string AccountUpdated = "platform.account_updated";
    public const string AccountPasswordSet = "platform.account_password_set";
    public const string AccountDeactivated = "platform.account_deactivated";
    public const string AccountReactivated = "platform.account_reactivated";
    public const string AccountRemoved = "platform.account_removed";

    /// <summary>The offline copy (no centre): the sealed key, the codes made and the file customers get.</summary>
    public const string OfflineKeySet = "platform.offline_key_set";
    public const string OfflineKeyRemoved = "platform.offline_key_removed";
    public const string OfflineCodeMade = "platform.offline_code_made";
    public const string OfflineCodesImported = "platform.offline_codes_imported";
    public const string OfflinePackageSet = "platform.offline_package_set";

    /// <summary>What the platform bills a centre: shown on the platform site only, never to the centre.</summary>
    public const string BillingPrefix = "platform.billing_";
    public const string BillingPeriodAdded = "platform.billing_period_added";
    public const string BillingPeriodUpdated = "platform.billing_period_updated";
    public const string BillingPeriodRemoved = "platform.billing_period_removed";
    public const string BillingPaymentAdded = "platform.billing_payment_added";
    public const string BillingPaymentRemoved = "platform.billing_payment_removed";
    public const string BillingReminderSent = "platform.billing_reminder_sent";

    /// <summary>What receipts and renewal reminders say (no centre): recorded in the platform's trail.</summary>
    public const string BillingSettingsSet = "platform.billing_settings_set";

    /// <summary>The areas the trail can be filtered by.</summary>
    public static IReadOnlySet<string> Areas { get; } =
        new HashSet<string>(["payments", "charges", "books", "expenses", "payroll", "exams", "students", "settings", "platform"], StringComparer.Ordinal);
}

public sealed record AuditItem(
    long Id,
    DateTime CreatedAtUtc,
    string ActorName,
    bool ByPlatform,
    string Action,
    string EntityType,
    string? EntityRef,
    string? Details);

/// <summary>
/// Records actions in the audit trail and lists them. <see cref="Record"/> only adds the entry
/// to the context, so it is saved by the same SaveChanges as the change it describes: both are
/// stored, or neither.
/// </summary>
public sealed class AuditLog(EduCoreDbContext db, ITenantContext tenant, ICurrentActor currentActor)
{
    public const int PageSize = 50;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Adds an entry for the request's centre (or none on the platform site).</summary>
    public void Record(string action, string entityType, object? entityRef, object? details = null) =>
        Add(action, entityType, entityRef, details, tenant.IsResolved ? tenant.CentreId : null, null);

    /// <summary>Records and saves at once, for changes that were saved elsewhere (e.g. by Identity).</summary>
    public async Task RecordNowAsync(string action, string entityType, object? entityRef, object? details = null, CancellationToken cancellationToken = default)
    {
        Record(action, entityType, entityRef, details);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Inserts a new row and its entry together. The entry names the row by its id, which the
    /// database gives only on insert, so the row is saved first and the entry second, in one
    /// transaction: both are stored, or neither. On a retry the context is cleared and the row
    /// built again by <paramref name="build"/>, so nothing else may be waiting in the context.
    /// </summary>
    public async Task<T> AddAsync<T>(
        Func<T> build,
        string action,
        string entityType,
        Func<T, object?> entityRef,
        Func<T, object?> details,
        CancellationToken cancellationToken = default) where T : class
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(entityRef);
        ArgumentNullException.ThrowIfNull(details);
        T entity = null!;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            entity = build();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            db.Add(entity);
            await db.SaveChangesAsync(cancellationToken);
            Record(action, entityType, entityRef(entity), details(entity));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
        return entity;
    }

    /// <summary>
    /// <see cref="AddAsync{T}"/> for platform administration: the entry is about
    /// <paramref name="centreId"/>, not the request's centre.
    /// </summary>
    public async Task<T> AddForAsync<T>(
        int centreId,
        Func<T> build,
        string action,
        string entityType,
        Func<T, object?> entityRef,
        Func<T, object?> details,
        CancellationToken cancellationToken = default) where T : class
    {
        ArgumentNullException.ThrowIfNull(build);
        ArgumentNullException.ThrowIfNull(entityRef);
        ArgumentNullException.ThrowIfNull(details);
        T entity = null!;
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            entity = build();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            db.Add(entity);
            await db.SaveChangesAsync(cancellationToken);
            RecordFor(centreId, action, entityType, entityRef(entity), details(entity));
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
        return entity;
    }

    /// <summary>Adds an entry about a given centre (platform administration).</summary>
    public void RecordFor(int centreId, string action, string entityType, object? entityRef, object? details = null) =>
        Add(action, entityType, entityRef, details, centreId, null);

    /// <summary>Adds an entry about a centre that is being created in the same save.</summary>
    public void RecordFor(Centre centre, string action, string entityType, object? entityRef, object? details = null) =>
        Add(action, entityType, entityRef, details, null, centre);

    /// <summary>The trail of the request's centre, newest first.</summary>
    public Task<PagedResult<AuditItem>> ListAsync(string? area, int page, CancellationToken cancellationToken = default) =>
        ListForAsync(tenant.CentreId, area, page, PageSize, includeBilling: false, cancellationToken);

    /// <summary>The centre's trail as <see cref="ListAsync"/> filters it, every row on one page (up to the export cap; Total tells if more matched).</summary>
    public Task<PagedResult<AuditItem>> ListAllAsync(string? area, CancellationToken cancellationToken = default) =>
        ListForAsync(tenant.CentreId, area, 1, ExportLimits.MaxRows, includeBilling: false, cancellationToken);

    /// <summary>The trail of any centre (platform administration), newest first.</summary>
    public Task<PagedResult<AuditItem>> ListForAsync(int centreId, string? area, int page, CancellationToken cancellationToken = default) =>
        ListForAsync(centreId, area, page, PageSize, includeBilling: true, cancellationToken);

    /// <summary>
    /// The trail newest first. What the platform bills the centre is left out of the centre's own
    /// view (<paramref name="includeBilling"/> false).
    /// </summary>
    private async Task<PagedResult<AuditItem>> ListForAsync(int? centreId, string? area, int page, int pageSize, bool includeBilling, CancellationToken cancellationToken)
    {
        page = Math.Clamp(page, 1, 10_000);
        var query = db.AuditEntries.AsNoTracking().Where(e => e.CentreId == centreId);
        if (!includeBilling)
        {
            query = query.Where(e => !e.Action.StartsWith(AuditActions.BillingPrefix));
        }

        if (area is not null && AuditActions.Areas.Contains(area))
        {
            var prefix = area + ".";
            query = query.Where(e => e.Action.StartsWith(prefix));
        }

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new AuditItem(e.Id, e.CreatedAtUtc, e.ActorName, e.ByPlatform, e.Action, e.EntityType, e.EntityRef, e.Details))
            .ToListAsync(cancellationToken);
        return new PagedResult<AuditItem>(items, total, page, pageSize);
    }

    private void Add(string action, string entityType, object? entityRef, object? details, int? centreId, Centre? centre)
    {
        var actor = currentActor.Actor;
        var json = details is null ? null : JsonSerializer.Serialize(details, Json);
        db.AuditEntries.Add(new AuditEntry
        {
            CentreId = centreId,
            Centre = centre,
            ActorUserId = actor?.UserId,
            ActorName = Truncate(actor?.Name ?? "system", AuditEntry.ActorNameMaxLength),
            ByPlatform = tenant.IsPlatform || currentActor.OnPlatformSite,
            Action = action,
            EntityType = entityType,
            EntityRef = entityRef is null ? null : Truncate(Convert.ToString(entityRef, System.Globalization.CultureInfo.InvariantCulture) ?? "", AuditEntry.EntityRefMaxLength),
            Details = json is null ? null : Truncate(json, AuditEntry.DetailsMaxLength),
        });
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
