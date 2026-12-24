namespace EduCore.Infrastructure.Identity;

/// <summary>
/// What an employee account may do on top of reading the centre's lists. Managers always have
/// every permission. Stored on the user as one integer (flags), read again on every request that
/// needs one, so a change applies at the person's next request without signing them out.
/// </summary>
[Flags]
public enum StaffRights
{
    None = 0,
    RecordPayments = 1 << 0,
    VoidReceipts = 1 << 1,
    Discounts = 1 << 2,
    Attendance = 1 << 3,
    Exams = 1 << 4,
    Students = 1 << 5,
    Groups = 1 << 6,
    Expenses = 1 << 7,
    FinanceReports = 1 << 8,
    AuditLog = 1 << 9,
}

/// <summary>One permission as the API and the staff page show it.</summary>
public sealed record StaffPermissionInfo(StaffRights Value, string Key, string Name);

public static class StaffPermissions
{
    /// <summary>
    /// A new employee, and every employee that existed before permissions: the front desk, exactly
    /// what employees could do until then (take payments, take attendance, enter exams and marks,
    /// add and edit students and put them in groups). Nothing about money going out or totals.
    /// </summary>
    public const StaffRights FrontDesk =
        StaffRights.RecordPayments | StaffRights.Attendance | StaffRights.Exams | StaffRights.Students;

    /// <summary>In the order the staff page lists them.</summary>
    public static readonly IReadOnlyList<StaffPermissionInfo> All =
    [
        new(StaffRights.RecordPayments, "payments", "تسجيل الدفع"),
        new(StaffRights.VoidReceipts, "void_receipts", "إلغاء إيصال"),
        new(StaffRights.Discounts, "discounts", "الخصومات"),
        new(StaffRights.Attendance, "attendance", "الحضور"),
        new(StaffRights.Exams, "exams", "الامتحانات والدرجات"),
        new(StaffRights.Students, "students", "الطلاب: إضافة وتعديل"),
        new(StaffRights.Groups, "groups", "المجموعات"),
        new(StaffRights.Expenses, "expenses", "المصروفات"),
        new(StaffRights.FinanceReports, "finance_reports", "التقارير المالية"),
        new(StaffRights.AuditLog, "audit_log", "سجل العمليات"),
    ];

    public static StaffRights Everything { get; } = All.Aggregate(StaffRights.None, (all, p) => all | p.Value);

    public static StaffPermissionInfo Info(StaffRights permission) => All.Single(p => p.Value == permission);

    /// <summary>The keys of the permissions in <paramref name="permissions"/>, in list order.</summary>
    public static IReadOnlyList<string> Keys(StaffRights permissions) =>
        [.. All.Where(p => permissions.HasFlag(p.Value)).Select(p => p.Key)];

    public static StaffRights? FromKey(string? key) =>
        All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.Ordinal))?.Value;

    /// <summary>The message a refused request carries.</summary>
    public static string Refusal(StaffRights permission) =>
        $"حسابك ليس له صلاحية «{Info(permission).Name}». يستطيع مدير السنتر إضافتها لك من صفحة الحسابات.";
}
