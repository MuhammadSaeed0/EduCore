using EduCore.Domain.Common;

namespace EduCore.Domain.Billing;

/// <summary>The part of a payment that pays one charge.</summary>
public class PaymentAllocation : ITenantEntity
{
    public int Id { get; set; }

    public int CentreId { get; set; }

    public int PaymentId { get; set; }

    public Payment? Payment { get; set; }

    public int ChargeId { get; set; }

    public MonthlyCharge? Charge { get; set; }

    public int AmountPiasters { get; set; }
}
