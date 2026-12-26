using EduCore.Domain.Billing;
using EduCore.Domain.Plans;

namespace EduCore.Domain.Centres;

/// <summary>
/// An educational centre: the tenant of the platform. Global (not tenant-scoped).
/// </summary>
public class Centre
{
    public const int NameMaxLength = 150;
    public const int SlugMaxLength = 63;
    public const int PhoneMaxLength = 30;
    public const int AddressMaxLength = 300;
    public const int CurrencyLength = 3;
    public const int ReminderTemplateMaxLength = 1000;

    public int Id { get; set; }

    /// <summary>Stable, URL-safe identifier used by platform administration. Unique.</summary>
    public string Slug { get; set; } = "";

    public string Name { get; set; } = "";

    public string? Phone { get; set; }

    public string? Address { get; set; }

    /// <summary>The centre's own wording for WhatsApp payment reminders; null uses the default wording.</summary>
    public string? ReminderTemplate { get; set; }

    /// <summary>When a manager first saved the reminder wording (even unchanged); null until then.</summary>
    public DateTime? ReminderTemplateReviewedAtUtc { get; set; }

    /// <summary>When a manager hid the setup checklist on the home page; null while it shows.</summary>
    public DateTime? SetupChecklistHiddenAtUtc { get; set; }

    /// <summary>The siblings discount given when monthly charges are made; null while the centre has none.</summary>
    public SiblingDiscountKind? SiblingDiscountKind { get; set; }

    /// <summary>Basis points or piasters, by <see cref="SiblingDiscountKind"/>.</summary>
    public int? SiblingDiscountValue { get; set; }

    /// <summary>Every sibling gets the discount; otherwise from the second one on.</summary>
    public bool SiblingDiscountForAll { get; set; }

    /// <summary>Absences in a row the bell tells about; null uses the default.</summary>
    public int? AlertAbsencesInARow { get; set; }

    /// <summary>The day of the month after which the bell tells about money still due for it; null uses the default.</summary>
    public int? AlertDueAfterDay { get; set; }

    /// <summary>ISO 4217 currency code.</summary>
    public string Currency { get; set; } = "EGP";

    public CentreStatus Status { get; set; } = CentreStatus.Active;

    /// <summary>The centre's subscription plan; it decides which features the centre may use.</summary>
    public int PlanId { get; set; } = Plan.BasicId;

    public Plan? Plan { get; set; }

    /// <summary>
    /// The centre joined before the plans were split anew (December 2026): on any plan it keeps what
    /// every centre had then, and its plan sets no limits. Set once, by the migration.
    /// </summary>
    public bool IsEarlyCentre { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public List<CentreDomain> Domains { get; set; } = [];
}
