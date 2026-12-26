namespace EduCore.Infrastructure.Features;

public enum FeatureTier
{
    /// <summary>In every plan.</summary>
    Basic = 1,

    /// <summary>Only in the full plan.</summary>
    Full = 2,

    /// <summary>In the standard and full plans.</summary>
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

    /// <summary>A sign-in account for each teacher, and the pages it opens.</summary>
    public const string TeacherAccounts = "teacher_accounts";

    /// <summary>The guardian's monthly report as a link. The printed report is in every plan.</summary>
    public const string ReportLink = "report_link";

    /// <summary>The bell in the top bar.</summary>
    public const string Alerts = "alerts";

    /// <summary>The last six months on the managers' home page.</summary>
    public const string Trend = "trend";

    /// <summary>Waiting lists of full groups. A group's size is in every plan.</summary>
    public const string WaitingList = "waiting_list";

    /// <summary>The centre's own colours, fonts, shape and design, on top of the logo and footer every centre has.</summary>
    public const string CentreLook = "centre_look";

    public static readonly IReadOnlyList<FeatureDefinition> All =
    [
        new(Attendance, FeatureTier.Basic, OnByDefault: true, IsAvailable: true),
        new(Billing, FeatureTier.Basic, OnByDefault: true, IsAvailable: true),
        new(MonthlyReport, FeatureTier.Basic, OnByDefault: true, IsAvailable: true),
        new(TeacherAccounts, FeatureTier.Standard, OnByDefault: true, IsAvailable: true),
        new(ReportLink, FeatureTier.Standard, OnByDefault: true, IsAvailable: true),
        new(Alerts, FeatureTier.Standard, OnByDefault: true, IsAvailable: true),
        new(Trend, FeatureTier.Standard, OnByDefault: true, IsAvailable: true),
        new(WaitingList, FeatureTier.Standard, OnByDefault: true, IsAvailable: true),
        new(CentreLook, FeatureTier.Standard, OnByDefault: true, IsAvailable: true),
        new(Exams, FeatureTier.Standard, OnByDefault: false, IsAvailable: true),
        new(Expenses, FeatureTier.Standard, OnByDefault: false, IsAvailable: true),
        new(TeacherPayroll, FeatureTier.Full, OnByDefault: false, IsAvailable: true),
        new(AuditLog, FeatureTier.Full, OnByDefault: true, IsAvailable: true),
        new(AdvancedBranding, FeatureTier.Full, OnByDefault: false, IsAvailable: true),
        new(ThemeSwitcher, FeatureTier.Standard, OnByDefault: false, IsAvailable: true, PlatformOnly: true),
    ];

    /// <summary>
    /// What every centre had, on any plan, before the split of December 2026: centres from then keep
    /// it (<see cref="Domain.Centres.Centre.IsEarlyCentre"/>). A fixed list: features added or moved
    /// since are not part of it.
    /// </summary>
    public static readonly IReadOnlyList<string> KeptByEarlyCentres =
        [AuditLog, ThemeSwitcher, TeacherAccounts, ReportLink, Alerts, Trend, WaitingList, CentreLook];

    public static FeatureDefinition? Find(string? key) =>
        All.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.Ordinal));
}
