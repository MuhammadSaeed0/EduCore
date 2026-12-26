using EduCore.Domain.Common;

namespace EduCore.Domain.Students;

/// <summary>
/// A read-only link to one student's report of one month, sent to the guardian. Whoever has the
/// link opens the report without signing in, until it ends or a manager stops it. Only the hash of
/// the link's token is kept, so the table (or a backup of it) opens nothing.
/// </summary>
public class ReportLink : ITenantEntity
{
    public const int TokenHashLength = 32;
    public const int UserNameMaxLength = 150;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public int StudentId { get; set; }

    public Student? Student { get; set; }

    /// <summary>First day of the month the report is about.</summary>
    public DateOnly Month { get; set; }

    /// <summary>SHA-256 of the token in the link. The token itself is never stored.</summary>
    public byte[] TokenHash { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Who sent it, by the name they had then (the audit trail keeps the account).</summary>
    public string CreatedByName { get; set; } = "";

    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>When a manager stopped it before its time.</summary>
    public DateTime? RevokedAtUtc { get; set; }
}
