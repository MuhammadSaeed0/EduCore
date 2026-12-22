using EduCore.Domain.Attendance;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Attendance;

/// <param name="LongestRun">Most sessions in a row the student was absent without an excuse.</param>
public sealed record AbsenceGroup(int GroupId, string GroupName, int Absent, int Excused, int LongestRun);

/// <param name="Absent">Absences without an excuse, in all the student's groups.</param>
/// <param name="Consecutive">Absent without an excuse in at least the asked number of sessions in a row of one group.</param>
/// <param name="LastPresentOn">The last day the student attended any group, up to the month's end.</param>
public sealed record AbsenceRow(
    int StudentId,
    string FullName,
    string GradeName,
    string? GuardianName,
    string? GuardianPhone,
    string? Phone,
    int Absent,
    int Excused,
    int LongestRun,
    bool Consecutive,
    DateOnly? LastPresentOn,
    IReadOnlyList<AbsenceGroup> Groups);

public sealed record AbsenceReport(DateOnly Month, int MinAbsences, int Consecutive, IReadOnlyList<AbsenceRow> Items);

/// <param name="MinAbsences">Students with fewer absences (excused or not) are left out.</param>
/// <param name="Consecutive">How many unexcused absences in a row raise the flag.</param>
public sealed record AbsenceQuery(
    DateOnly Month,
    int? GroupId = null,
    int MinAbsences = AbsenceReportService.DefaultMinAbsences,
    int Consecutive = AbsenceReportService.DefaultConsecutive,
    bool ConsecutiveOnly = false,
    int? StudentId = null);

/// <summary>
/// Who missed sessions in a month: active students, in the active groups they are still in.
/// A group the student has left does not count, nor do its sessions from before they joined.
/// </summary>
public sealed class AbsenceReportService(EduCoreDbContext db)
{
    public const int DefaultMinAbsences = 2;
    public const int DefaultConsecutive = 2;
    public const int MaxMinAbsences = 31;
    public const int MaxConsecutive = 10;

    public async Task<AbsenceReport> ReportAsync(AbsenceQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var start = Months.Start(query.Month);
        var end = start.AddMonths(1);

        var records = await db.AttendanceRecords.AsNoTracking()
            .Where(r => r.Session!.Date >= start && r.Session.Date < end
                && (query.GroupId == null || r.Session.GroupId == query.GroupId)
                && (query.StudentId == null || r.StudentId == query.StudentId)
                && r.Student!.IsActive
                && r.Session.Group!.IsActive
                && db.Enrollments.Any(e => e.StudentId == r.StudentId && e.GroupId == r.Session.GroupId
                    && e.LeftOn == null && e.EnrolledOn <= r.Session.Date))
            .Select(r => new
            {
                r.StudentId,
                r.Student!.FullName,
                GradeName = r.Student.Grade!.Name,
                r.Student.GuardianName,
                r.Student.GuardianPhone,
                r.Student.Phone,
                r.Session!.GroupId,
                GroupName = r.Session.Group!.Name,
                r.Session.Date,
                r.Status,
            })
            .ToListAsync(cancellationToken);

        var rows = records
            .GroupBy(r => r.StudentId)
            .Select(student =>
            {
                var groups = student
                    .GroupBy(r => (r.GroupId, r.GroupName))
                    .Select(g =>
                    {
                        var ordered = g.OrderBy(r => r.Date).Select(r => r.Status).ToList();
                        return new AbsenceGroup(
                            g.Key.GroupId,
                            g.Key.GroupName,
                            ordered.Count(s => s == AttendanceStatus.Absent),
                            ordered.Count(s => s == AttendanceStatus.Excused),
                            LongestRun(ordered));
                    })
                    .Where(g => g.Absent + g.Excused > 0)
                    .OrderByDescending(g => g.Absent + g.Excused)
                    .ThenBy(g => g.GroupName, StringComparer.Ordinal)
                    .ToList();
                var first = student.First();
                var longest = groups.Count == 0 ? 0 : groups.Max(g => g.LongestRun);
                return new AbsenceRow(
                    student.Key,
                    first.FullName,
                    first.GradeName,
                    first.GuardianName,
                    first.GuardianPhone,
                    first.Phone,
                    groups.Sum(g => g.Absent),
                    groups.Sum(g => g.Excused),
                    longest,
                    longest >= query.Consecutive,
                    null,
                    groups);
            })
            .Where(r => r.Absent + r.Excused >= query.MinAbsences && (!query.ConsecutiveOnly || r.Consecutive))
            .ToList();

        if (rows.Count > 0)
        {
            var ids = rows.Select(r => r.StudentId).ToList();
            var lastPresent = await db.AttendanceRecords.AsNoTracking()
                .Where(r => ids.Contains(r.StudentId) && r.Status == AttendanceStatus.Present && r.Session!.Date < end)
                .GroupBy(r => r.StudentId)
                .Select(g => new { StudentId = g.Key, Last = g.Max(r => r.Session!.Date) })
                .ToDictionaryAsync(x => x.StudentId, x => x.Last, cancellationToken);
            rows = rows
                .Select(r => r with { LastPresentOn = lastPresent.TryGetValue(r.StudentId, out var day) ? day : null })
                .ToList();
        }

        var items = rows
            .OrderByDescending(r => r.Absent + r.Excused)
            .ThenByDescending(r => r.Absent)
            .ThenBy(r => r.FullName, StringComparer.Ordinal)
            .ToList();
        return new AbsenceReport(start, query.MinAbsences, query.Consecutive, items);
    }

    /// <summary>Most unexcused absences in a row; an excused absence or attending ends a run.</summary>
    public static int LongestRun(IEnumerable<AttendanceStatus> statuses)
    {
        ArgumentNullException.ThrowIfNull(statuses);
        int longest = 0, current = 0;
        foreach (var status in statuses)
        {
            current = status == AttendanceStatus.Absent ? current + 1 : 0;
            longest = Math.Max(longest, current);
        }

        return longest;
    }
}
