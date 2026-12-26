using EduCore.Domain.Academics;
using EduCore.Domain.Common;

namespace EduCore.Domain.Students;

/// <summary>
/// A student waiting for a seat in a full group. The order is the order they were added in
/// (<see cref="Id"/>); the entry goes when the student is enrolled, archived or taken off by hand.
/// </summary>
public class WaitingEntry : ITenantEntity
{
    public const int NoteMaxLength = 200;
    public const int UserNameMaxLength = 200;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public int GroupId { get; set; }

    public Group? Group { get; set; }

    public int StudentId { get; set; }

    public Student? Student { get; set; }

    public string? Note { get; set; }

    public string CreatedByName { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }
}
