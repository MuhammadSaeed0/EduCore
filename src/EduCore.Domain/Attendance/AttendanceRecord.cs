using EduCore.Domain.Common;
using EduCore.Domain.Students;

namespace EduCore.Domain.Attendance;

/// <summary>Whether one student attended one session.</summary>
public class AttendanceRecord : ITenantEntity
{
    public int Id { get; set; }

    public int CentreId { get; set; }

    public int SessionId { get; set; }

    public GroupSession? Session { get; set; }

    public int StudentId { get; set; }

    public Student? Student { get; set; }

    public AttendanceStatus Status { get; set; }
}

/// <summary>Stored and sent as numbers (1, 2, 3).</summary>
public enum AttendanceStatus : byte
{
    Present = 1,
    Absent = 2,
    Excused = 3,
}
