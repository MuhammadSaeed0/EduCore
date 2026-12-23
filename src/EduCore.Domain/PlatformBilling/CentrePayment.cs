using EduCore.Domain.Billing;
using EduCore.Domain.Centres;

namespace EduCore.Domain.PlatformBilling;

/// <summary>
/// Money a centre paid the platform. Platform data, not centre data: it is not an
/// ITenantEntity and centres never read it.
/// </summary>
public class CentrePayment
{
    public const int ReferenceMaxLength = 100;
    public const int NotesMaxLength = 500;
    public const int RecordedByNameMaxLength = 150;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public Centre? Centre { get; set; }

    public int AmountPiasters { get; set; }

    public DateOnly PaidOn { get; set; }

    public PaymentMethod Method { get; set; } = PaymentMethod.Cash;

    public string? Reference { get; set; }

    public string? Notes { get; set; }

    public int? RecordedByUserId { get; set; }

    public string RecordedByName { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }
}
