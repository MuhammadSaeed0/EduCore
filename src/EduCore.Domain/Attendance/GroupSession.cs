using EduCore.Domain.Academics;
using EduCore.Domain.Common;

namespace EduCore.Domain.Attendance;

/// <summary>One meeting of a group on a date, with the attendance taken at it.</summary>
public class GroupSession : ITenantEntity
{
    public const int NotesMaxLength = 500;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public int GroupId { get; set; }

    public Group? Group { get; set; }

    public DateOnly Date { get; set; }

    public string? Notes { get; set; }

    public List<AttendanceRecord> Records { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }
}
