using EduCore.Domain.Academics;
using EduCore.Domain.Common;
using EduCore.Domain.Students;

namespace EduCore.Domain.Billing;

/// <summary>
/// What a student owes for one group in one month. The amount is copied from the group's fee
/// when the charge is created, so later fee changes do not rewrite past months.
/// <see cref="PaidPiasters"/> is the total of allocations from payments that are not voided,
/// less what was refunded of them; the database refuses a value above the net amount, and <see cref="Version"/> makes concurrent
/// payments on the same charge fail instead of overpaying it.
/// </summary>
public class MonthlyCharge : ITenantEntity
{
    public const int DiscountReasonMaxLength = 200;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public int StudentId { get; set; }

    public Student? Student { get; set; }

    public int GroupId { get; set; }

    public Group? Group { get; set; }

    /// <summary>First day of the month charged.</summary>
    public DateOnly Month { get; set; }

    public int AmountPiasters { get; set; }

    public int DiscountPiasters { get; set; }

    public string? DiscountReason { get; set; }

    public int PaidPiasters { get; set; }

    public int NetPiasters => AmountPiasters - DiscountPiasters;

    public int RemainingPiasters => NetPiasters - PaidPiasters;

    public byte[] Version { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }
}
