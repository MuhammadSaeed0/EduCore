using EduCore.Domain.Common;

namespace EduCore.Domain.Billing;

/// <summary>
/// Money given back out of a payment, for one of the charges it paid: that charge's paid amount
/// goes down by it. The refunds of a payment's charge never pass what the payment put on that
/// charge. Refunds are never edited or deleted, and a refunded payment cannot be voided any more
/// (the money already left the drawer on the refund's own date). The recorder is taken from the
/// signed-in user, never from the request.
/// </summary>
public class Refund : ITenantEntity
{
    public const int ReasonMaxLength = 200;
    public const int UserNameMaxLength = 150;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public int PaymentId { get; set; }

    public Payment? Payment { get; set; }

    public int ChargeId { get; set; }

    public MonthlyCharge? Charge { get; set; }

    public int AmountPiasters { get; set; }

    /// <summary>The day the money went back; not before the payment.</summary>
    public DateOnly RefundedOn { get; set; }

    /// <summary>How it was given back, whatever way it was paid.</summary>
    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;

    public string Reason { get; set; } = "";

    public int RecordedByUserId { get; set; }

    /// <summary>The recorder's name when the money was given back (kept for receipts).</summary>
    public string RecordedByName { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }
}
