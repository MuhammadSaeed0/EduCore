using EduCore.Domain.Common;

namespace EduCore.Domain.Limits;

/// <summary>
/// The most records of one kind a centre may have, set by the platform administration. Without
/// a row, or with <see cref="IsUnlimited"/>, there is no cap and no check at all.
/// </summary>
public class CentreLimit : ITenantEntity
{
    public const int KeyMaxLength = 40;

    /// <summary>The highest cap the platform can type; anything above is "unlimited" instead.</summary>
    public const int MaxValue = 1_000_000;

    public int Id { get; set; }

    public int CentreId { get; set; }

    /// <summary>One of the keys in the code-side registry (LimitKeys).</summary>
    public string Key { get; set; } = "";

    /// <summary>The cap; ignored while <see cref="IsUnlimited"/>.</summary>
    public int Value { get; set; }

    public bool IsUnlimited { get; set; }

    public int? UpdatedByUserId { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}
