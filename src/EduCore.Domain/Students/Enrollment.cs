using EduCore.Domain.Academics;
using EduCore.Domain.Common;

namespace EduCore.Domain.Students;

/// <summary>A student's membership of a group. Ended enrollments are kept for history.</summary>
public class Enrollment : ITenantEntity
{
    public int Id { get; set; }

    public int CentreId { get; set; }

    public int StudentId { get; set; }

    public Student? Student { get; set; }

    public int GroupId { get; set; }

    public Group? Group { get; set; }

    public DateOnly EnrolledOn { get; set; }

    /// <summary>Null while the enrollment is active.</summary>
    public DateOnly? LeftOn { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}
