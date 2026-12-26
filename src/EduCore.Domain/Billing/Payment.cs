using EduCore.Domain.Common;
using EduCore.Domain.Students;

namespace EduCore.Domain.Billing;

/// <summary>
/// Money received from a student, split over their charges. Payments are never edited or
/// deleted: a mistake is voided (by a manager, with a reason) and stays in the history.
/// The recorder and voider are taken from the signed-in user, never from the request.
/// </summary>
public class Payment : ITenantEntity
{
    public const int NotesMaxLength = 500;
    public const int VoidReasonMaxLength = 200;
    public const int UserNameMaxLength = 150;
    public const int ReferenceMaxLength = 100;

    public int Id { get; set; }

    public int CentreId { get; set; }

    /// <summary>Sequential per centre, shown on receipts.</summary>
    public int ReceiptNumber { get; set; }

    public int StudentId { get; set; }

    public Student? Student { get; set; }

    public int AmountPiasters { get; set; }

    public DateOnly PaidOn { get; set; }

    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;

    /// <summary>A transfer or wallet reference, for methods other than cash; null for cash.</summary>
    public string? Reference { get; set; }

    public string? Notes { get; set; }

    public int RecordedByUserId { get; set; }

    /// <summary>The recorder's name when the payment was taken (kept for receipts).</summary>
    public string RecordedByName { get; set; } = "";

    public List<PaymentAllocation> Allocations { get; set; } = [];

    public List<Refund> Refunds { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? VoidedAtUtc { get; set; }

    public int? VoidedByUserId { get; set; }

    public string? VoidedByName { get; set; }

    public string? VoidReason { get; set; }

    public bool IsVoided => VoidedAtUtc is not null;
}
