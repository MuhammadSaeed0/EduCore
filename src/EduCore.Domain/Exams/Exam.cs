using EduCore.Domain.Academics;
using EduCore.Domain.Common;

namespace EduCore.Domain.Exams;

/// <summary>An exam a group sat on one day, marked out of <see cref="MaxScore"/>.</summary>
public class Exam : ITenantEntity
{
    public const int TitleMaxLength = 100;

    /// <summary>The highest full mark allowed; scores and marks have at most two decimals.</summary>
    public const decimal MaxMaxScore = 1000m;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public int GroupId { get; set; }

    public Group? Group { get; set; }

    public string Title { get; set; } = "";

    public DateOnly HeldOn { get; set; }

    public decimal MaxScore { get; set; }

    public List<ExamResult> Results { get; set; } = [];

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }
}
