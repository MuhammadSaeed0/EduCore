using EduCore.Api.Features;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Attendance sheets. Managers and employees take and correct attendance.</summary>
[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Attendance)]
public sealed class AttendanceController(AttendanceService attendance) : EduCoreControllerBase
{
    [HttpGet("groups/{id:int}/sessions")]
    public async Task<ActionResult<IReadOnlyList<SessionSummary>>> List(
        int id, [FromQuery] string? from, [FromQuery] string? to, CancellationToken cancellationToken)
    {
        DateOnly? start = null, end = null;
        if (from is not null)
        {
            if (!TryParseDate(from, out var value))
            {
                return Invalid("from", ErrorCodes.OutOfRange);
            }

            start = value;
        }

        if (to is not null)
        {
            if (!TryParseDate(to, out var value))
            {
                return Invalid("to", ErrorCodes.OutOfRange);
            }

            end = value;
        }

        return FromResult(await attendance.ListSessionsAsync(id, start, end, cancellationToken));
    }

    [HttpGet("groups/{id:int}/sessions/{date}")]
    public async Task<ActionResult<SessionView>> Get(int id, string date, CancellationToken cancellationToken) =>
        TryParseDate(date, out var day)
            ? FromResult(await attendance.GetSessionAsync(id, day, cancellationToken))
            : Invalid("date", ErrorCodes.OutOfRange);

    [HttpPut("groups/{id:int}/sessions/{date}")]
    public async Task<ActionResult<SessionView>> Save(int id, string date, SessionInput request, CancellationToken cancellationToken) =>
        TryParseDate(date, out var day)
            ? FromResult(await attendance.SaveSessionAsync(id, day, request, cancellationToken))
            : Invalid("date", ErrorCodes.OutOfRange);

    [HttpGet("students/{id:int}/attendance")]
    public async Task<ActionResult<IReadOnlyList<StudentAttendanceItem>>> ForStudent(int id, CancellationToken cancellationToken) =>
        FromResult(await attendance.ForStudentAsync(id, cancellationToken));
}
