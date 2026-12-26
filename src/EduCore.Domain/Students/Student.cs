using EduCore.Domain.Academics;
using EduCore.Domain.Common;

namespace EduCore.Domain.Students;

/// <summary>
/// A student of one centre. Guardian details are kept on the student for now; they move to a
/// separate table when guardians get their own features (portal, messaging).
/// </summary>
public class Student : INumberedEntity
{
    public const int FullNameMaxLength = 150;
    public const int PhoneMaxLength = 20;
    public const int GuardianNameMaxLength = 150;
    public const int GuardianRelationMaxLength = 30;
    public const int SchoolMaxLength = 150;
    public const int NotesMaxLength = 1000;

    public int Id { get; set; }

    public int CentreId { get; set; }

    /// <summary>The student's number in the centre (1, 2, 3…); the first part of their attendance card codes.</summary>
    public int Number { get; set; }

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
    /// A manager took the student out of the siblings discount (for example two families sharing
    /// one phone): no discount, and not counted as anyone's sibling.
    /// </summary>
    public bool SiblingDiscountExcluded { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public List<Enrollment> Enrollments { get; set; } = [];
}
