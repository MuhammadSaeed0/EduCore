using EduCore.Domain.Attendance;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Exams;
using EduCore.Infrastructure.Payroll;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Teaching;

/// <summary>One of the teacher's own groups: what <see cref="GroupView"/> has, without the monthly fee.</summary>
public sealed record TeacherGroupView(
    int Id,
    string Name,
    int SubjectId,
    string SubjectName,
    int GradeId,
    string GradeName,
    int TeacherId,
    string TeacherName,
    bool IsActive,
    int ActiveStudents,
    IReadOnlyList<ScheduleView> Schedules);

/// <summary>A student of the group as the teacher sees them; <see cref="Phone"/> only when the manager allows it.</summary>
/// <param name="IsMember">In the group today (others left, and keep their history).</param>
public sealed record TeacherStudentRow(int StudentId, string FullName, string? Phone, bool IsMember, int Present, int Absent, int Excused);

/// <summary>A student's attendance and marks in one of the teacher's groups (nothing from other groups).</summary>
public sealed record TeacherStudentHistory(
    int StudentId,
    string FullName,
    string? Phone,
    int GroupId,
    string GroupName,
    IReadOnlyList<StudentAttendanceItem> Attendance,
    IReadOnlyList<StudentExamItem> Exams);

public sealed record TeacherPayoutItem(int Number, DateOnly PaidOn, int AmountPiasters);

/// <summary>The teacher's own pay for a month: their lines only, read-only.</summary>
public sealed record TeacherPayrollView(
    DateOnly Month,
    IReadOnlyList<PayLine> Lines,
    int DuePiasters,
    int PaidPiasters,
    int RemainingPiasters,
    IReadOnlyList<TeacherPayoutItem> Payouts);

/// <summary>The signed-in teacher: their teacher record and whether they may see students' phones.</summary>
public sealed record SignedInTeacher(int TeacherId, bool ShowStudentPhones);

/// <summary>
/// The signed-in teacher of this request, read from the database once per request (not from the
/// sign-in cookie): an account the manager disabled, or a teacher archived, has no access from the
/// next request on. Null for anyone else.
/// </summary>
public sealed class TeacherScope(EduCoreDbContext db, ICurrentActor actor, ITenantContext tenant)
{
    private SignedInTeacher? _me;
    private bool _loaded;

    public async Task<SignedInTeacher?> CurrentAsync(CancellationToken cancellationToken = default)
    {
        if (_loaded)
        {
            return _me;
        }

        _loaded = true;
        if (actor.Actor is { } current && tenant.IsResolved && !tenant.IsPlatform)
        {
            var centreId = tenant.CentreId;
            _me = await db.Users.AsNoTracking()
                .Where(u => u.Id == current.UserId && u.CentreId == centreId && u.IsActive && u.TeacherId != null)
                .Where(u => db.Teachers.Any(t => t.Id == u.TeacherId && t.IsActive))
                .Select(u => new SignedInTeacher(u.TeacherId!.Value, u.ShowStudentPhones))
                .FirstOrDefaultAsync(cancellationToken);
        }

        return _me;
    }
}

/// <summary>
/// What a teacher reaches, always within their own groups of their own centre (the tenant filter
/// keeps other centres out; every method here checks the group is the teacher's). Another teacher's
/// group, exam or student answers "not found", as if it did not exist.
/// </summary>
public sealed class TeacherPortalService(
    EduCoreDbContext db,
    GroupService groups,
    AttendanceService attendance,
    ExamService exams,
    PayrollService payroll)
{
    public async Task<IReadOnlyList<TeacherGroupView>> GroupsAsync(SignedInTeacher me, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(me);
        var list = await groups.ListAsync(new GroupFilter(TeacherId: me.TeacherId), cancellationToken);
        return [.. list.Select(View)];
    }

    public async Task<Result<TeacherGroupView>> GroupAsync(SignedInTeacher me, int groupId, CancellationToken cancellationToken = default)
    {
        if (!await OwnsGroupAsync(me, groupId, cancellationToken))
        {
            return Result<TeacherGroupView>.NotFound();
        }

        var group = await groups.GetAsync(groupId, cancellationToken);
        return group.Succeeded ? Result<TeacherGroupView>.Ok(View(group.Value!)) : Result<TeacherGroupView>.NotFound();
    }

    /// <summary>Everyone ever enrolled in the group: members first, then those who left, by name.</summary>
    public async Task<Result<IReadOnlyList<TeacherStudentRow>>> StudentsAsync(
        SignedInTeacher me, int groupId, DateOnly today, CancellationToken cancellationToken = default)
    {
        if (!await OwnsGroupAsync(me, groupId, cancellationToken))
        {
            return Result<IReadOnlyList<TeacherStudentRow>>.NotFound();
        }

        var enrolled = await db.Enrollments.AsNoTracking()
            .Where(e => e.GroupId == groupId)
            .Select(e => new { e.StudentId, e.EnrolledOn, e.LeftOn })
            .ToListAsync(cancellationToken);
        var ids = enrolled.Select(e => e.StudentId).Distinct().ToList();
        var members = enrolled
            .Where(e => e.EnrolledOn <= today && (e.LeftOn == null || e.LeftOn >= today))
            .Select(e => e.StudentId)
            .ToHashSet();
        var counts = await db.AttendanceRecords.AsNoTracking()
            .Where(r => r.Session!.GroupId == groupId && ids.Contains(r.StudentId))
            .GroupBy(r => new { r.StudentId, r.Status })
            .Select(g => new { g.Key.StudentId, g.Key.Status, Count = g.Count() })
            .ToListAsync(cancellationToken);
        int Count(int studentId, AttendanceStatus status) =>
            counts.Where(c => c.StudentId == studentId && c.Status == status).Sum(c => c.Count);

        var students = await db.Students.AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.FullName, s.Phone })
            .ToListAsync(cancellationToken);
        IReadOnlyList<TeacherStudentRow> rows = [.. students
            .Select(s => new TeacherStudentRow(
                s.Id,
                s.FullName,
                me.ShowStudentPhones ? s.Phone : null,
                members.Contains(s.Id),
                Count(s.Id, AttendanceStatus.Present),
                Count(s.Id, AttendanceStatus.Absent),
                Count(s.Id, AttendanceStatus.Excused)))
            .OrderByDescending(r => r.IsMember)
            .ThenBy(r => r.FullName, StringComparer.Ordinal)
            .ThenBy(r => r.StudentId)];
        return Result<IReadOnlyList<TeacherStudentRow>>.Ok(rows);
    }

    /// <summary>A student's history in the group; "not found" unless the student was ever enrolled in it.</summary>
    public async Task<Result<TeacherStudentHistory>> StudentAsync(
        SignedInTeacher me, int groupId, int studentId, CancellationToken cancellationToken = default)
    {
        if (!await OwnsGroupAsync(me, groupId, cancellationToken)
            || !await db.Enrollments.AnyAsync(e => e.GroupId == groupId && e.StudentId == studentId, cancellationToken))
        {
            return Result<TeacherStudentHistory>.NotFound();
        }

        var student = await db.Students.AsNoTracking()
            .Where(s => s.Id == studentId)
            .Select(s => new { s.FullName, s.Phone })
            .FirstAsync(cancellationToken);
        var groupName = await db.Groups.Where(g => g.Id == groupId).Select(g => g.Name).FirstAsync(cancellationToken);
        var visits = await db.AttendanceRecords.AsNoTracking()
            .Where(r => r.StudentId == studentId && r.Session!.GroupId == groupId)
            .OrderByDescending(r => r.Session!.Date)
            .Take(AttendanceService.MaxListed)
            .Select(r => new StudentAttendanceItem(r.SessionId, groupId, groupName, r.Session!.Date, r.Status))
            .ToListAsync(cancellationToken);
        var marks = await db.ExamResults.AsNoTracking()
            .Where(r => r.StudentId == studentId && r.Exam!.GroupId == groupId)
            .OrderByDescending(r => r.Exam!.HeldOn).ThenByDescending(r => r.ExamId)
            .Take(ExamService.MaxListed)
            .Select(r => new StudentExamItem(r.ExamId, groupId, groupName, r.Exam!.Title, r.Exam.HeldOn, r.Exam.MaxScore, r.Score, r.IsAbsent))
            .ToListAsync(cancellationToken);
        return Result<TeacherStudentHistory>.Ok(new TeacherStudentHistory(
            studentId, student.FullName, me.ShowStudentPhones ? student.Phone : null, groupId, groupName, visits, marks));
    }

    public async Task<Result<IReadOnlyList<SessionSummary>>> SessionsAsync(
        SignedInTeacher me, int groupId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default) =>
        await OwnsGroupAsync(me, groupId, cancellationToken)
            ? await attendance.ListSessionsAsync(groupId, from, to, cancellationToken)
            : Result<IReadOnlyList<SessionSummary>>.NotFound();

    public async Task<Result<SessionView>> SessionAsync(SignedInTeacher me, int groupId, DateOnly date, CancellationToken cancellationToken = default) =>
        await OwnsGroupAsync(me, groupId, cancellationToken)
            ? Redacted(me, await attendance.GetSessionAsync(groupId, date, cancellationToken))
            : Result<SessionView>.NotFound();

    public async Task<Result<SessionView>> SaveSessionAsync(
        SignedInTeacher me, int groupId, DateOnly date, SessionInput input, CancellationToken cancellationToken = default) =>
        await OwnsGroupAsync(me, groupId, cancellationToken)
            ? Redacted(me, await attendance.SaveSessionAsync(groupId, date, input, cancellationToken))
            : Result<SessionView>.NotFound();

    /// <summary>Exams of the teacher's groups; asking for another teacher's group lists nothing.</summary>
    public Task<PagedResult<ExamSummary>> ExamsAsync(SignedInTeacher me, int? groupId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(me);
        return exams.ListAsync(new ExamQuery(groupId, page, pageSize, me.TeacherId), cancellationToken);
    }

    public async Task<Result<ExamSheet>> ExamAsync(SignedInTeacher me, int examId, CancellationToken cancellationToken = default) =>
        await OwnsExamAsync(me, examId, cancellationToken)
            ? await exams.GetAsync(examId, cancellationToken)
            : Result<ExamSheet>.NotFound();

    /// <summary>A new exam for one of the teacher's groups; another group is refused as if it did not exist.</summary>
    public async Task<Result<ExamSheet>> CreateExamAsync(SignedInTeacher me, ExamInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.GroupId is { } groupId && !await OwnsGroupAsync(me, groupId, cancellationToken))
        {
            return Result<ExamSheet>.Invalid("groupId", ErrorCodes.NotFound);
        }

        return await exams.CreateAsync(input, cancellationToken);
    }

    public async Task<Result<ExamSheet>> UpdateExamAsync(SignedInTeacher me, int examId, ExamInput input, CancellationToken cancellationToken = default) =>
        await OwnsExamAsync(me, examId, cancellationToken)
            ? await exams.UpdateAsync(examId, input, cancellationToken)
            : Result<ExamSheet>.NotFound();

    public async Task<Result<ExamSheet>> SaveResultsAsync(SignedInTeacher me, int examId, ExamResultsInput input, CancellationToken cancellationToken = default) =>
        await OwnsExamAsync(me, examId, cancellationToken)
            ? await exams.SaveResultsAsync(examId, input, cancellationToken)
            : Result<ExamSheet>.NotFound();

    /// <summary>The teacher's own lines of the month's statement and what was paid to them for it.</summary>
    public async Task<Result<TeacherPayrollView>> PayrollAsync(SignedInTeacher me, DateOnly month, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(me);
        var statement = await payroll.StatementAsync(month, cancellationToken);
        if (!statement.Succeeded)
        {
            return Result<TeacherPayrollView>.Invalid("month", ErrorCodes.OutOfRange);
        }

        var mine = statement.Value!.Teachers.FirstOrDefault(t => t.TeacherId == me.TeacherId);
        var payouts = await db.TeacherPayouts.AsNoTracking()
            .Where(p => p.TeacherId == me.TeacherId && p.Month == month && p.VoidedAtUtc == null)
            .OrderBy(p => p.PaidOn).ThenBy(p => p.Number)
            .Select(p => new TeacherPayoutItem(p.Number, p.PaidOn, p.AmountPiasters))
            .ToListAsync(cancellationToken);
        var paid = payouts.Sum(p => p.AmountPiasters);
        var due = mine?.DuePiasters ?? 0;
        return Result<TeacherPayrollView>.Ok(new TeacherPayrollView(
            month, mine?.Lines ?? [], due, paid, Math.Max(0, due - paid), payouts));
    }

    private Task<bool> OwnsGroupAsync(SignedInTeacher me, int groupId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(me);
        return db.Groups.AnyAsync(g => g.Id == groupId && g.TeacherId == me.TeacherId, cancellationToken);
    }

    private Task<bool> OwnsExamAsync(SignedInTeacher me, int examId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(me);
        return db.Exams.AnyAsync(e => e.Id == examId && e.Group!.TeacherId == me.TeacherId, cancellationToken);
    }

    private static Result<SessionView> Redacted(SignedInTeacher me, Result<SessionView> result) =>
        result.Succeeded && !me.ShowStudentPhones
            ? Result<SessionView>.Ok(result.Value! with
            {
                Students = [.. result.Value!.Students.Select(r => r with { StudentPhone = null })],
            })
            : result;

    private static TeacherGroupView View(GroupView g) => new(
        g.Id, g.Name, g.SubjectId, g.SubjectName, g.GradeId, g.GradeName, g.TeacherId, g.TeacherName, g.IsActive, g.ActiveStudents, g.Schedules);
}
