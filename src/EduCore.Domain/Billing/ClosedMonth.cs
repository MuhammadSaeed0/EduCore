using EduCore.Domain.Common;

namespace EduCore.Domain.Billing;

/// <summary>
/// A month whose money records are locked. Months are closed in order, so the latest closed month
/// locks every day up to its end: payments, expenses and teacher payouts dated then can no longer be
/// recorded or voided, and that month's charges can no longer be generated or discounted. A manager
/// can reopen the latest closed month (with a reason, in the audit trail), which deletes its row.
/// </summary>
public class ClosedMonth : ITenantEntity
{
    public const int UserNameMaxLength = 150;

    public int Id { get; set; }

    public int CentreId { get; set; }

    /// <summary>First day of the month. Unique per centre.</summary>
    public DateOnly Month { get; set; }

    public int ClosedByUserId { get; set; }

    public string ClosedByName { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }
}
