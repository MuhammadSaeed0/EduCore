using EduCore.Api.Features;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Exams;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Students;
using EduCore.Infrastructure.Teaching;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// Everything a teacher's own account can reach: their groups, the attendance and marks of those
/// groups, and their own pay (read-only). Every call checks the group or exam is this teacher's,
/// in this centre; anything else answers 404. Staff endpoints refuse the Teacher role (403).
/// </summary>
[ApiController]
[Route("api/teacher")]
[RequireFeature(FeatureKeys.TeacherAccounts)]
[Authorize(Roles = Roles.Teacher)]
public sealed class TeacherPortalController(TeacherScope scope, TeacherPortalService portal, SessionChangeService changes, CentreClock clock) : EduCoreControllerBase
{
    [HttpGet("groups")]
    public async Task<ActionResult<IReadOnlyList<TeacherGroupView>>> Groups(CancellationToken cancellationToken) =>
        await scope.CurrentAsync(cancellationToken) is { } me
            ? Ok(await portal.GroupsAsync(me, cancellationToken))
            : NoTeacher();

    /// <summary>Cancelled and make-up sessions of the teacher's own groups.</summary>
    [HttpGet("session-changes")]
    public async Task<ActionResult<IReadOnlyList<SessionChangeView>>> SessionChanges(
        [FromQuery] string? from, [FromQuery] string? to, CancellationToken cancellationToken)
    {
        if (await scope.CurrentAsync(cancellationToken) is not { } me)
        {
            return NoTeacher();
        }

        return ReadPeriod(from, to, out var start, out var end) is { } invalid
            ? invalid
            : Ok(await changes.ListAsync(start, end, teacherId: me.TeacherId, cancellationToken: cancellationToken));
    }

    [HttpGet("groups/{id:int}")]
    public async Task<ActionResult<TeacherGroupView>> Group(int id, CancellationToken cancellationToken) =>
        await scope.CurrentAsync(cancellationToken) is { } me
            ? FromResult(await portal.GroupAsync(me, id, cancellationToken))
            : NoTeacher();

    [HttpGet("groups/{id:int}/students")]
    public async Task<ActionResult<IReadOnlyList<TeacherStudentRow>>> Students(int id, CancellationToken cancellationToken) =>
        await scope.CurrentAsync(cancellationToken) is { } me
            ? FromResult(await portal.StudentsAsync(me, id, clock.Today, cancellationToken))
            : NoTeacher();

    [HttpGet("groups/{id:int}/students/{studentId:int}")]
    public async Task<ActionResult<TeacherStudentHistory>> Student(int id, int studentId, CancellationToken cancellationToken) =>
        await scope.CurrentAsync(cancellationToken) is { } me
            ? FromResult(await portal.StudentAsync(me, id, studentId, cancellationToken))
            : NoTeacher();

    [HttpGet("groups/{id:int}/sessions")]
    [RequireFeature(FeatureKeys.Attendance)]
    public async Task<ActionResult<IReadOnlyList<SessionSummary>>> Sessions(
        int id, [FromQuery] string? from, [FromQuery] string? to, CancellationToken cancellationToken)
    {
        if (await scope.CurrentAsync(cancellationToken) is not { } me)
        {
            return NoTeacher();
        }

        if (ReadPeriod(from, to, out var start, out var end) is { } invalid)
        {
            return invalid;
        }

        return FromResult(await portal.SessionsAsync(me, id, start, end, cancellationToken));
    }

    [HttpGet("groups/{id:int}/sessions/{date}")]
    [RequireFeature(FeatureKeys.Attendance)]
    public async Task<ActionResult<SessionView>> Session(int id, string date, CancellationToken cancellationToken)
    {
        if (await scope.CurrentAsync(cancellationToken) is not { } me)
        {
            return NoTeacher();
        }

        return TryParseDate(date, out var day)
            ? FromResult(await portal.SessionAsync(me, id, day, cancellationToken))
            : Invalid("date", ErrorCodes.OutOfRange);
    }

    [HttpPut("groups/{id:int}/sessions/{date}")]
    [RequireFeature(FeatureKeys.Attendance)]
    public async Task<ActionResult<SessionView>> SaveSession(int id, string date, SessionInput request, CancellationToken cancellationToken)
    {
        if (await scope.CurrentAsync(cancellationToken) is not { } me)
        {
            return NoTeacher();
        }

        return TryParseDate(date, out var day)
            ? FromResult(await portal.SaveSessionAsync(me, id, day, request, cancellationToken))
            : Invalid("date", ErrorCodes.OutOfRange);
    }

    [HttpGet("exams")]
    [RequireFeature(FeatureKeys.Exams)]
    public async Task<ActionResult<PagedResult<ExamSummary>>> Exams(
        [FromQuery] int? groupId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = ExamQuery.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        await scope.CurrentAsync(cancellationToken) is { } me
            ? Ok(await portal.ExamsAsync(me, groupId, page, pageSize, cancellationToken))
            : NoTeacher();

    [HttpGet("exams/{id:int}")]
    [RequireFeature(FeatureKeys.Exams)]
    public async Task<ActionResult<ExamSheet>> Exam(int id, CancellationToken cancellationToken) =>
        await scope.CurrentAsync(cancellationToken) is { } me
            ? FromResult(await portal.ExamAsync(me, id, cancellationToken))
            : NoTeacher();

    [HttpPost("exams")]
    [RequireFeature(FeatureKeys.Exams)]
    public async Task<ActionResult<ExamSheet>> CreateExam(ExamInput request, CancellationToken cancellationToken) =>
        await scope.CurrentAsync(cancellationToken) is { } me
            ? FromResult(await portal.CreateExamAsync(me, request, cancellationToken), created: true)
            : NoTeacher();

    [HttpPut("exams/{id:int}")]
    [RequireFeature(FeatureKeys.Exams)]
    public async Task<ActionResult<ExamSheet>> UpdateExam(int id, ExamInput request, CancellationToken cancellationToken) =>
        await scope.CurrentAsync(cancellationToken) is { } me
            ? FromResult(await portal.UpdateExamAsync(me, id, request, cancellationToken))
            : NoTeacher();

    [HttpPut("exams/{id:int}/results")]
    [RequireFeature(FeatureKeys.Exams)]
    public async Task<ActionResult<ExamSheet>> SaveResults(int id, ExamResultsInput request, CancellationToken cancellationToken) =>
        await scope.CurrentAsync(cancellationToken) is { } me
            ? FromResult(await portal.SaveResultsAsync(me, id, request, cancellationToken))
            : NoTeacher();

    /// <summary>The teacher's own pay for a month (default: this month). Read-only.</summary>
    [HttpGet("payroll")]
    [RequireFeature(FeatureKeys.TeacherPayroll)]
    public async Task<ActionResult<TeacherPayrollView>> Payroll([FromQuery] string? month, CancellationToken cancellationToken)
    {
        if (await scope.CurrentAsync(cancellationToken) is not { } me)
        {
            return NoTeacher();
        }

        var value = Months.Start(clock.Today);
        if (month is not null && !TryParseMonth(month, out value))
        {
            return Invalid("month", ErrorCodes.OutOfRange);
        }

        return FromResult(await portal.PayrollAsync(me, value, cancellationToken));
    }

    /// <summary>A Teacher-role session whose account was turned off, or whose teacher was archived.</summary>
    private ObjectResult NoTeacher() => Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "This account has no teacher access.",
        extensions: new Dictionary<string, object?> { ["code"] = "no_teacher" });
}
