namespace EduCore.Infrastructure.Features;

public enum FeatureTier
{
    /// <summary>In every plan; on unless the centre switches it off.</summary>
    Basic = 1,

    /// <summary>Only in the full plan; off until the centre switches it on.</summary>
    Full = 2,

    /// <summary>In the standard and full plans; off until the centre switches it on.</summary>
    Standard = 3,
}

/// <param name="Key">Stable key stored in PlanFeatures and CentreFeatures.</param>
/// <param name="Tier">Which plans include it.</param>
/// <param name="OnByDefault">Whether it is on for a centre that has not chosen.</param>
/// <param name="IsAvailable">False for features that are planned but not built yet.</param>
/// <param name="PlatformOnly">Switched by platform admins only; a centre's managers cannot change it.</param>
public sealed record FeatureDefinition(string Key, FeatureTier Tier, bool OnByDefault, bool IsAvailable, bool PlatformOnly = false);

/// <summary>
/// The features that can be switched per centre. Keys live in code because the code enforces them;
/// which plan includes which key is data (PlanFeatures). Students, groups, teachers, the grade and
/// subject lists, users and sign-in are core and never switched off.
/// </summary>
public static class FeatureKeys
{
    public const string Attendance = "attendance";
    public const string Billing = "billing";
    public const string MonthlyReport = "monthly_report";
    public const string Exams = "exams";
    public const string Expenses = "expenses";
    public const string TeacherPayroll = "teacher_payroll";

    /// <summary>The centre's own view of its audit trail. Entries are recorded either way.</summary>
    public const string AuditLog = "audit_log";

    /// <summary>Top navigation layout and a sign-in picture, on top of the colour, logo and footer every centre has.</summary>
    public const string AdvancedBranding = "advanced_branding";

    /// <summary>The centre may switch between the designs the platform allowed it. Platform only.</summary>
    public const string ThemeSwitcher = "theme_switcher";

    public static readonly IReadOnlyList<FeatureDefinition> All =
    [
        new(Attendance, FeatureTier.Basic, OnByDefault: true, IsAvailable: true),
        new(Billing, FeatureTier.Basic, OnByDefault: true, IsAvailable: true),
        new(MonthlyReport, FeatureTier.Basic, OnByDefault: true, IsAvailable: true),
        new(AuditLog, FeatureTier.Basic, OnByDefault: true, IsAvailable: true),
        new(Exams, FeatureTier.Standard, OnByDefault: false, IsAvailable: true),
        new(Expenses, FeatureTier.Standard, OnByDefault: false, IsAvailable: true),
        new(TeacherPayroll, FeatureTier.Full, OnByDefault: false, IsAvailable: true),
        new(AdvancedBranding, FeatureTier.Full, OnByDefault: false, IsAvailable: true),
        new(ThemeSwitcher, FeatureTier.Basic, OnByDefault: false, IsAvailable: true, PlatformOnly: true),
    ];

    public static FeatureDefinition? Find(string? key) =>
        All.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal));
}
