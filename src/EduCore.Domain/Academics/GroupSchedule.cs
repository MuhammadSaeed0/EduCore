using EduCore.Domain.Common;

namespace EduCore.Domain.Academics;

/// <summary>A weekly recurring session time of a group.</summary>
public class GroupSchedule : ITenantEntity
{
    public int Id { get; set; }

    public int CentreId { get; set; }

    public int GroupId { get; set; }

    public DayOfWeek Day { get; set; }

    public TimeOnly StartTime { get; set; }

    public TimeOnly EndTime { get; set; }
}
