using EduCore.Domain.Academics;
using EduCore.Domain.Common;

namespace EduCore.Domain.Payroll;

/// <summary>
/// Money paid to a teacher for a month. The amount is stored as paid, not recalculated: what the
/// statement says is due can change later (late payments, voids), what was handed over does not.
/// Never edited or deleted: a mistake is voided by a manager with a reason.
/// </summary>
public class TeacherPayout : ITenantEntity
{
    public const int NotesMaxLength = 500;
    public const int VoidReasonMaxLength = 200;
    public const int UserNameMaxLength = 150;
    public const int MaxAmountPiasters = 100_000_000;

    public int Id { get; set; }

    public int CentreId { get; set; }

    /// <summary>Sequential per centre.</summary>
    public int Number { get; set; }

    public int TeacherId { get; set; }

    public Teacher? Teacher { get; set; }

    /// <summary>First day of the month the payout is for.</summary>
    public DateOnly Month { get; set; }

    public int AmountPiasters { get; set; }

    public DateOnly PaidOn { get; set; }

    public string? Notes { get; set; }

    public int RecordedByUserId { get; set; }

    public string RecordedByName { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? VoidedAtUtc { get; set; }

    public int? VoidedByUserId { get; set; }

    public string? VoidedByName { get; set; }

    public string? VoidReason { get; set; }

    public bool IsVoided => VoidedAtUtc is not null;
}
