using EduCore.Domain.Academics;
using EduCore.Domain.Common;

namespace EduCore.Domain.Students;

/// <summary>
/// A student of one centre. Guardian details are kept on the student for now; they move to a
/// separate table when guardians get their own features (portal, messaging).
/// </summary>
public class Student : ITenantEntity
{
    public const int FullNameMaxLength = 150;
    public const int PhoneMaxLength = 20;
    public const int GuardianNameMaxLength = 150;
    public const int GuardianRelationMaxLength = 30;
    public const int SchoolMaxLength = 150;
    public const int NotesMaxLength = 1000;

    /// <summary>Digits only, so a keyboard-style scanner types it the same under any keyboard layout.</summary>
    public const int CardCodeLength = 12;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public string FullName { get; set; } = "";

    /// <summary>Normalised digits only.</summary>
    public string? Phone { get; set; }

    public int GradeId { get; set; }

    public Grade? Grade { get; set; }

    public string? GuardianName { get; set; }

    /// <summary>Normalised digits only.</summary>
    public string? GuardianPhone { get; set; }

    /// <summary>Free text such as "الأب" or "الأم".</summary>
    public string? GuardianRelation { get; set; }

    public string? School { get; set; }

    public string? Notes { get; set; }

    public DateOnly JoinedOn { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The random code printed as a QR on the student's attendance card. Given when the card is first
    /// shown, and replaced when a card is lost so the old one stops working.
    /// </summary>
    public string? CardCode { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public List<Enrollment> Enrollments { get; set; } = [];
}
