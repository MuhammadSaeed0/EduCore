using System.Globalization;
using EduCore.Domain.Limits;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Limits;

/// <summary>
/// One kind of record a centre creates. <see cref="Usage"/> counts what takes a slot: active or
/// not voided rows, so archiving or voiding frees one.
/// </summary>
/// <param name="Key">Stored in CentreLimits.Key.</param>
/// <param name="Name">Arabic name of the list, for the screens.</param>
/// <param name="Unit">Arabic noun for one record, for the refusal message.</param>
public sealed record LimitDefinition(
    string Key,
    string Name,
    string Unit,
    Func<EduCoreDbContext, int, CancellationToken, Task<int>> Usage);

/// <summary>Every limit the platform can set. A new key needs no migration, only an entry here.</summary>
public static class LimitKeys
{
    public const string Students = "students";
    public const string Teachers = "teachers";
    public const string Staff = "staff";
    public const string Groups = "groups";
    public const string Grades = "grades";
    public const string Subjects = "subjects";
    public const string Enrollments = "enrollments";
    public const string Exams = "exams";
    public const string Expenses = "expenses";
    public const string Payments = "payments";
    public const string Charges = "charges";
    public const string Payouts = "payouts";
    public const string AttendanceSessions = "attendance_sessions";

    public static IReadOnlyList<LimitDefinition> All { get; } =
    [
        new(Students, "الطلاب", "طالب", (db, _, ct) => db.Students.CountAsync(s => s.IsActive, ct)),
        new(Teachers, "المدرسون", "مدرس", (db, _, ct) => db.Teachers.CountAsync(t => t.IsActive, ct)),
        new(Staff, "حسابات الموظفين والمديرين", "حساب", (db, centreId, ct) =>
            db.Users.CountAsync(u => u.CentreId == centreId && u.IsActive && u.TeacherId == null, ct)),
        new(Groups, "المجموعات", "مجموعة", (db, _, ct) => db.Groups.CountAsync(g => g.IsActive, ct)),
        new(Grades, "الصفوف الدراسية", "صف دراسي", (db, _, ct) => db.Grades.CountAsync(g => g.IsActive, ct)),
        new(Subjects, "المواد", "مادة", (db, _, ct) => db.Subjects.CountAsync(s => s.IsActive, ct)),
        new(Enrollments, "تسجيلات الطلاب في المجموعات", "تسجيل", (db, _, ct) =>
            db.Enrollments.CountAsync(e => e.LeftOn == null, ct)),
        new(Exams, "الامتحانات", "امتحان", (db, _, ct) => db.Exams.CountAsync(ct)),
        new(Expenses, "المصروفات", "مصروف", (db, _, ct) => db.Expenses.CountAsync(e => e.VoidedAtUtc == null, ct)),
        new(Payments, "المدفوعات والإيصالات", "إيصال", (db, _, ct) => db.Payments.CountAsync(p => p.VoidedAtUtc == null, ct)),
        new(Charges, "الاشتراكات الشهرية", "اشتراك شهري", (db, _, ct) => db.MonthlyCharges.CountAsync(ct)),
        new(Payouts, "صرف مرتبات المدرسين", "صرف مرتب", (db, _, ct) =>
            db.TeacherPayouts.CountAsync(p => p.VoidedAtUtc == null, ct)),
        new(AttendanceSessions, "حصص الحضور", "حصة", (db, _, ct) => db.GroupSessions.CountAsync(ct)),
    ];

    public static LimitDefinition? Find(string? key) => All.FirstOrDefault(d => d.Key == key);
}

/// <summary>A limit as the screens show it. <see cref="Value"/> is null while unlimited.</summary>
/// <param name="PlanValue">What the centre's plan sets by itself; null where it sets nothing.</param>
public sealed record LimitState(string Key, string Name, int Usage, int? Value, bool IsUnlimited, int? PlanValue = null);

public sealed record LimitInput(string? Key, int? Value, bool IsUnlimited);

public sealed record LimitsInput(IReadOnlyList<LimitInput>? Limits);

/// <summary>
/// The centre's caps on what it creates, checked on the server in each create path before the
/// insert, and before an archived student or a stopped staff account comes back
/// (<see cref="ReturnRefusalAsync"/>). They come from its plan (<see cref="PlanLimits"/>) unless the platform sets its own through a scope bound to the
/// centre; the centre reads them. Editing and deleting are never limited, and a cap below the
/// current usage deletes nothing.
/// </summary>
public sealed class LimitService(EduCoreDbContext db, ITenantContext tenant, AuditLog audit)
{
    /// <summary>Every limit with the centre's usage next to it.</summary>
    public async Task<IReadOnlyList<LimitState>> ListAsync(CancellationToken cancellationToken = default)
    {
        var plan = await PlanAsync(cancellationToken);
        var rows = await db.CentreLimits.AsNoTracking()
            .ToDictionaryAsync(l => l.Key, l => new OwnLimit(l.Value, l.IsUnlimited), cancellationToken);
        var list = new List<LimitState>(LimitKeys.All.Count);
        foreach (var definition in LimitKeys.All)
        {
            var usage = await definition.Usage(db, tenant.CentreId, cancellationToken);
            var cap = plan.Cap(definition.Key, rows.GetValueOrDefault(definition.Key));
            list.Add(new LimitState(definition.Key, definition.Name, usage, cap, cap is null, plan.Default(definition.Key)));
        }

        return list;
    }

    /// <summary>The cap on <paramref name="key"/> now; null while unlimited.</summary>
    public async Task<int?> CapAsync(string key, CancellationToken cancellationToken = default)
    {
        var own = await db.CentreLimits.AsNoTracking()
            .Where(l => l.Key == key)
            .Select(l => new OwnLimit(l.Value, l.IsUnlimited))
            .FirstOrDefaultAsync(cancellationToken);
        return (await PlanAsync(cancellationToken)).Cap(key, own);
    }

    /// <summary>How many more records of <paramref name="key"/> fit; null while unlimited.</summary>
    public async Task<int?> RoomAsync(string key, CancellationToken cancellationToken = default)
    {
        var definition = LimitKeys.Find(key) ?? throw new ArgumentException($"Unknown limit '{key}'.", nameof(key));
        if (await CapAsync(key, cancellationToken) is not { } cap)
        {
            return null;
        }

        return Math.Max(0, cap - await definition.Usage(db, tenant.CentreId, cancellationToken));
    }

    /// <summary>
    /// Null when <paramref name="adding"/> more records fit; otherwise the refusal in Arabic. A
    /// request that adds several counts as a whole: it fits entirely or not at all.
    /// </summary>
    public async Task<string?> RefusalAsync(string key, int adding = 1, CancellationToken cancellationToken = default)
    {
        if (adding <= 0)
        {
            return null;
        }

        var definition = LimitKeys.Find(key) ?? throw new ArgumentException($"Unknown limit '{key}'.", nameof(key));
        if (await CapAsync(key, cancellationToken) is not { } cap)
        {
            return null;
        }

        var usage = await definition.Usage(db, tenant.CentreId, cancellationToken);
        if (usage + adding <= cap)
        {
            return null;
        }

        var message = $"وصلت للحد المسموح: {Arabic(cap)} {definition.Unit}.";
        if (adding > 1)
        {
            var left = Math.Max(0, cap - usage);
            message += $" المطلوب إضافة {Arabic(adding)} والمتبقي {Arabic(left)} فقط، فلم يُضف شيء.";
        }

        return message;
    }

    /// <summary>
    /// The refusal for one archived or stopped record coming back: it takes a slot like a new one.
    /// Not in centres from before the plans had caps, which could always bring one back.
    /// </summary>
    public async Task<string?> ReturnRefusalAsync(string key, CancellationToken cancellationToken = default) =>
        (await PlanAsync(cancellationToken)).IsEarlyCentre ? null : await RefusalAsync(key, 1, cancellationToken);

    /// <summary>Platform only: saves the limits sent, each change recorded with its old and new value.</summary>
    public async Task<Result<IReadOnlyList<LimitState>>> SetAsync(LimitsInput input, int? actorUserId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var limits = input.Limits ?? [];
        if (limits.Count == 0)
        {
            errors.Add("limits", ErrorCodes.Required);
        }

        if (limits.Select(l => l.Key).Distinct(StringComparer.Ordinal).Count() != limits.Count)
        {
            errors.Add("limits", ErrorCodes.Duplicated);
        }

        foreach (var limit in limits)
        {
            if (LimitKeys.Find(limit.Key) is null)
            {
                errors.Add("limits", ErrorCodes.OutOfRange);
            }
            else if (!limit.IsUnlimited && limit.Value is null)
            {
                errors.Add(limit.Key!, ErrorCodes.Required);
            }
            else if (!limit.IsUnlimited && limit.Value is < 0 or > CentreLimit.MaxValue)
            {
                errors.Add(limit.Key!, ErrorCodes.OutOfRange);
            }
        }

        if (errors.Any)
        {
            return Result<IReadOnlyList<LimitState>>.Invalid(errors);
        }

        var plan = await PlanAsync(cancellationToken);
        var rows = await db.CentreLimits.ToDictionaryAsync(l => l.Key, cancellationToken);
        foreach (var limit in limits)
        {
            var row = rows.GetValueOrDefault(limit.Key!);
            var oldValue = plan.Cap(limit.Key!, row is null ? null : new OwnLimit(row.Value, row.IsUnlimited));
            var newValue = limit.IsUnlimited ? (int?)null : limit.Value;
            if (newValue == plan.Default(limit.Key!))
            {
                // What the plan sets anyway: the centre follows its plan again, whichever it moves to.
                if (row is not null)
                {
                    db.CentreLimits.Remove(row);
                }
            }
            else if (oldValue != newValue)
            {
                if (row is null)
                {
                    row = new CentreLimit { Key = limit.Key! };
                    db.CentreLimits.Add(row);
                }

                row.IsUnlimited = limit.IsUnlimited;
                row.Value = limit.Value ?? 0;
                row.UpdatedByUserId = actorUserId;
                row.UpdatedAtUtc = DateTime.UtcNow;
            }

            if (oldValue == newValue)
            {
                continue;
            }

            audit.Record(AuditActions.LimitSet, "limit", limit.Key, new
            {
                LimitKeys.Find(limit.Key!)!.Name,
                Old = Describe(oldValue),
                New = Describe(newValue),
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result<IReadOnlyList<LimitState>>.Ok(await ListAsync(cancellationToken));
    }

    private async Task<CentrePlan> PlanAsync(CancellationToken cancellationToken)
    {
        var centreId = tenant.CentreId;
        return await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentrePlan(c.PlanId, c.IsEarlyCentre))
            .FirstAsync(cancellationToken);
    }

    private sealed record CentrePlan(int PlanId, bool IsEarlyCentre)
    {
        public int? Default(string key) => PlanLimits.Of(PlanId, IsEarlyCentre, key);

        public int? Cap(string key, OwnLimit? own) => PlanLimits.Effective(PlanId, IsEarlyCentre, key, own);
    }

    private static string Describe(int? value) =>
        value?.ToString(CultureInfo.InvariantCulture) ?? "unlimited";

    /// <summary>Eastern Arabic digits, as the message is read in Arabic.</summary>
    internal static string Arabic(int number) =>
        string.Concat(number.ToString(CultureInfo.InvariantCulture).Select(c => char.IsAsciiDigit(c) ? (char)('٠' + (c - '0')) : c));
}
