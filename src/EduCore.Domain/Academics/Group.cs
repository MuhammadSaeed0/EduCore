using EduCore.Domain.Common;

namespace EduCore.Domain.Academics;

/// <summary>A class of students for one subject, grade and teacher.</summary>
public class Group : INumberedEntity
{
    public const int NameMaxLength = 150;
    public const int MaxSchedules = 14;

    /// <summary>Upper bound for the monthly fee, in piasters (100,000 EGP).</summary>
    public const int MaxMonthlyFeePiasters = 10_000_000;

    public int Id { get; set; }

    public int CentreId { get; set; }

    /// <summary>The group's number in the centre (1, 2, 3…); the second part of its attendance card codes.</summary>
    public int Number { get; set; }

    public string Name { get; set; } = "";

    public int SubjectId { get; set; }

    public Subject? Subject { get; set; }

    public int GradeId { get; set; }

    public Grade? Grade { get; set; }

    public int TeacherId { get; set; }

    public Teacher? Teacher { get; set; }

    /// <summary>Monthly subscription fee in the centre's minor currency unit (piasters).</summary>
    public int MonthlyFeePiasters { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }

    public List<GroupSchedule> Schedules { get; set; } = [];
}
