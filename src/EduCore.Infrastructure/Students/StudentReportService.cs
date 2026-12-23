using EduCore.Domain.Attendance;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Students;

/// <summary>The student's sessions in one group in the month, by how they were marked.</summary>
public sealed record ReportAttendance(int GroupId, string GroupName, int Present, int Absent, int Excused);

/// <summary>An exam held in the month: the student's mark (or absence) and the group's average over those who sat it.</summary>
public sealed record ReportExam(int ExamId, string GroupName, string Title, DateOnly HeldOn, decimal MaxScore, decimal? Score, bool IsAbsent, decimal? Average);

/// <summary>The month's subscription in one group, as it stands now.</summary>
public sealed record ReportCharge(int ChargeId, string GroupName, int NetPiasters, int PaidPiasters, int RemainingPiasters);

/// <summary>
/// The month's charges and what is still owed for earlier months (<see cref="ArrearsPiasters"/>).
/// </summary>
public sealed record ReportMoney(IReadOnlyList<ReportCharge> Lines, int DuePiasters, int PaidPiasters, int RemainingPiasters, int ArrearsPiasters);

/// <summary>
/// One student's month for the guardian. A section is null when its feature is off for the
/// centre, so the page leaves it out.
/// </summary>
public sealed record StudentMonthlyReport(
    int StudentId,
    string FullName,
    string GradeName,
    string? GuardianName,
    DateOnly Month,
    IReadOnlyList<ReportAttendance>? Attendance,
    IReadOnlyList<ReportExam>? Exams,
    ReportMoney? Money);

/// <summary>
/// The monthly report a centre prints for a guardian: attendance per group, the month's exams and
/// the money side. Everything goes through the centre's query filters, so another centre's
/// student is simply not found.
/// </summary>
public sealed class StudentReportService(EduCoreDbContext db, FeatureService features)
{
    public async Task<Result<StudentMonthlyReport>> MonthlyAsync(int studentId, DateOnly month, CancellationToken cancellationToken = default)
    {
        var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId)
            .Select(s => new { s.Id, s.FullName, GradeName = s.Grade!.Name, s.GuardianName })
            .FirstOrDefaultAsync(cancellationToken);
        if (student is null)
        {
            return Result<StudentMonthlyReport>.NotFound();
        }

        var first = Months.Start(month);
        var next = first.AddMonths(1);
        var attendance = await features.IsEnabledAsync(FeatureKeys.Attendance, cancellationToken)
            ? await AttendanceAsync(studentId, first, next, cancellationToken)
            : null;
        var exams = await features.IsEnabledAsync(FeatureKeys.Exams, cancellationToken)
            ? await ExamsAsync(studentId, first, next, cancellationToken)
            : null;
        var money = await features.IsEnabledAsync(FeatureKeys.Billing, cancellationToken)
            ? await MoneyAsync(studentId, first, cancellationToken)
            : null;
        return Result<StudentMonthlyReport>.Ok(new StudentMonthlyReport(
            student.Id, student.FullName, student.GradeName, student.GuardianName, first, attendance, exams, money));
    }

    /// <summary>
    /// Every group the student was marked in during the month, plus active groups the student
    /// belonged to then without a session yet (all zeros), by group name.
    /// </summary>
    private async Task<IReadOnlyList<ReportAttendance>> AttendanceAsync(int studentId, DateOnly first, DateOnly next, CancellationToken cancellationToken)
    {
        var marked = await db.AttendanceRecords.AsNoTracking()
            .Where(r => r.StudentId == studentId && r.Session!.Date >= first && r.Session.Date < next)
            .GroupBy(r => new { r.Session!.GroupId, r.Session.Group!.Name })
            .Select(g => new ReportAttendance(
                g.Key.GroupId,
                g.Key.Name,
                g.Count(r => r.Status == AttendanceStatus.Present),
                g.Count(r => r.Status == AttendanceStatus.Absent),
                g.Count(r => r.Status == AttendanceStatus.Excused)))
            .ToListAsync(cancellationToken);

        var enrolled = await db.Enrollments.AsNoTracking()
            .Where(e => e.StudentId == studentId && e.Group!.IsActive)
            .Where(Membership.DuringMonth(first))
            .Select(e => new { e.GroupId, e.Group!.Name })
            .Distinct()
            .ToListAsync(cancellationToken);

        var seen = marked.Select(m => m.GroupId).ToHashSet();
        return marked
            .Concat(enrolled.Where(e => !seen.Contains(e.GroupId)).Select(e => new ReportAttendance(e.GroupId, e.Name, 0, 0, 0)))
            .OrderBy(a => a.GroupName, StringComparer.CurrentCulture).ThenBy(a => a.GroupId)
            .ToList();
    }

    private async Task<IReadOnlyList<ReportExam>> ExamsAsync(int studentId, DateOnly first, DateOnly next, CancellationToken cancellationToken)
    {
        var exams = await db.ExamResults.AsNoTracking()
            .Where(r => r.StudentId == studentId && r.Exam!.HeldOn >= first && r.Exam.HeldOn < next)
            .OrderBy(r => r.Exam!.HeldOn).ThenBy(r => r.Exam!.Group!.Name).ThenBy(r => r.ExamId)
            .Select(r => new ReportExam(
                r.ExamId,
                r.Exam!.Group!.Name,
                r.Exam.Title,
                r.Exam.HeldOn,
                r.Exam.MaxScore,
                r.Score,
                r.IsAbsent,
                r.Exam.Results.Where(x => !x.IsAbsent).Average(x => x.Score)))
            .ToListAsync(cancellationToken);
        return exams.Select(e => e.Average is { } average ? e with { Average = decimal.Round(average, 2) } : e).ToList();
    }

    private async Task<ReportMoney> MoneyAsync(int studentId, DateOnly first, CancellationToken cancellationToken)
    {
        var lines = await db.MonthlyCharges.AsNoTracking()
            .Where(c => c.StudentId == studentId && c.Month == first)
            .OrderBy(c => c.Group!.Name).ThenBy(c => c.Id)
            .Select(c => new ReportCharge(
                c.Id,
                c.Group!.Name,
                c.AmountPiasters - c.DiscountPiasters,
                c.PaidPiasters,
                c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters))
            .ToListAsync(cancellationToken);
        var arrears = await db.MonthlyCharges.AsNoTracking()
            .Where(c => c.StudentId == studentId && c.Month < first)
            .SumAsync(c => c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters, cancellationToken);
        return new ReportMoney(
            lines, lines.Sum(l => l.NetPiasters), lines.Sum(l => l.PaidPiasters), lines.Sum(l => l.RemainingPiasters), arrears);
    }
}
