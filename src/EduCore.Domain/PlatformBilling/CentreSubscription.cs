using EduCore.Domain.Centres;
using EduCore.Domain.Plans;

namespace EduCore.Domain.PlatformBilling;

/// <summary>
/// A period a centre is billed for by the platform: the plan, its price and the days it covers
/// (both ends included). Periods of one centre never overlap. Platform data, not centre data:
/// it is not an ITenantEntity and centres never read it.
/// </summary>
public class CentreSubscription
{
    public const int NotesMaxLength = 500;

    /// <summary>The highest price the platform can type, in piasters (one million pounds).</summary>
    public const int MaxPricePiasters = 100_000_000;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public Centre? Centre { get; set; }

    public int PlanId { get; set; }

    public Plan? Plan { get; set; }

    public int PricePiasters { get; set; }

    public DateOnly StartsOn { get; set; }

    public DateOnly EndsOn { get; set; }

    public string? Notes { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }
}
