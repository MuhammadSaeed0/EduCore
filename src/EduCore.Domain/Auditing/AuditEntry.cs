using EduCore.Domain.Centres;

namespace EduCore.Domain.Auditing;

/// <summary>
/// One recorded action: who did what to which record, and when. Entries are only ever added;
/// the database context refuses to change or delete them.
/// Not an <see cref="ITenantEntity"/>: platform admins record actions on centres they do not
/// belong to. Reads are always scoped to one centre explicitly.
/// </summary>
public class AuditEntry
{
    public const int ActorNameMaxLength = 150;
    public const int ActionMaxLength = 50;
    public const int EntityTypeMaxLength = 50;
    public const int EntityRefMaxLength = 100;
    public const int DetailsMaxLength = 2000;

    public long Id { get; set; }

    /// <summary>The centre the action concerns; null for platform-wide actions.</summary>
    public int? CentreId { get; set; }

    public Centre? Centre { get; set; }

    /// <summary>The signed-in user; null for system actions.</summary>
    public int? ActorUserId { get; set; }

    public string ActorName { get; set; } = "";

    /// <summary>True when a platform admin did it (from the platform site).</summary>
    public bool ByPlatform { get; set; }

    /// <summary>Machine-readable action, e.g. "payment.voided".</summary>
    public string Action { get; set; } = "";

    public string EntityType { get; set; } = "";

    /// <summary>A reference people recognise: an id, a receipt number, a month, a feature key.</summary>
    public string? EntityRef { get; set; }

    /// <summary>A small JSON object with the values that matter for this action. Never secrets.</summary>
    public string? Details { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
