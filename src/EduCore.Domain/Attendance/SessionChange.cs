using EduCore.Domain.Academics;
using EduCore.Domain.Common;

namespace EduCore.Domain.Attendance;

public enum SessionChangeKind : byte
{
    /// <summary>The group does not meet on a day its schedule has.</summary>
    Cancelled = 1,

    /// <summary>The group meets once on a day (and time) its schedule does not have.</summary>
    MakeUp = 2,
}

/// <summary>
/// A one-off difference from a group's weekly schedule on one date. Attendance is still kept in
/// <see cref="GroupSession"/>: a change only says whether the group meets that day, and when.
/// </summary>
public class SessionChange : ITenantEntity
{
    public const int ReasonMaxLength = 200;
    public const int UserNameMaxLength = 200;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public int GroupId { get; set; }

    public Group? Group { get; set; }

    public DateOnly Date { get; set; }

    public SessionChangeKind Kind { get; set; }

    /// <summary>Why it was cancelled (required), or a note on the make-up.</summary>
    public string? Reason { get; set; }

    /// <summary>When the make-up starts; null for a cancellation.</summary>
    public TimeOnly? StartTime { get; set; }

    public TimeOnly? EndTime { get; set; }

    /// <summary>The cancelled date a make-up stands in for, when it does.</summary>
    public DateOnly? ReplacesDate { get; set; }

    public string CreatedByName { get; set; } = "";

    public DateTime CreatedAtUtc { get; set; }
}
