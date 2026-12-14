using EduCore.Domain.Common;
using EduCore.Domain.Students;

namespace EduCore.Domain.Exams;

/// <summary>One student's mark in one exam, or that they were absent (then <see cref="Score"/> is null).</summary>
public class ExamResult : ITenantEntity
{
    public int Id { get; set; }

    public int CentreId { get; set; }

    public int ExamId { get; set; }

    public Exam? Exam { get; set; }

    public int StudentId { get; set; }

    public Student? Student { get; set; }

    public decimal? Score { get; set; }

    public bool IsAbsent { get; set; }
}
