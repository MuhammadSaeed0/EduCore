using EduCore.Domain.Academics;
using EduCore.Domain.Common;

namespace EduCore.Domain.Payroll;

/// <summary>How a group's teacher is paid (stored as a number).</summary>
public enum PayKind : byte
{
    /// <summary>A share of what was collected for the month's charges of the group.</summary>
    Percentage = 1,

    /// <summary>A fixed amount for every session held in the month.</summary>
    PerSession = 2,

    /// <summary>A fixed amount per month, for months the group was active (sessions or charges).</summary>
    FixedMonthly = 3,
}

/// <summary>
/// The deal with the teacher of one group from a month on. A month uses the group's row with the
/// latest <see cref="EffectiveFrom"/> not after it, so changing the deal never rewrites earlier
/// months. A row without a kind means "no rule" from that month; a group without a rule earns
/// nothing in the statement.
/// </summary>
public class GroupPayRule : ITenantEntity
{
    /// <summary>100% in basis points.</summary>
    public const int MaxPercentBasisPoints = 10_000;

    /// <summary>Upper bound for a per-session or monthly amount, in piasters (1,000,000 EGP).</summary>
    public const int MaxAmountPiasters = 100_000_000;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public int GroupId { get; set; }

    public Group? Group { get; set; }

    /// <summary>First day of the first month the row applies to.</summary>
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>Null: no rule from <see cref="EffectiveFrom"/> on.</summary>
    public PayKind? Kind { get; set; }

    /// <summary>For <see cref="PayKind.Percentage"/>: 7000 = 70%.</summary>
    public int? PercentBasisPoints { get; set; }

    /// <summary>For <see cref="PayKind.PerSession"/> and <see cref="PayKind.FixedMonthly"/>.</summary>
    public int? AmountPiasters { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }
}
