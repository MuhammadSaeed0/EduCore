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
public sealed class AttendanceController(AttendanceService attendance, StudentCardService cards) : EduCoreControllerBase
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

    /// <summary>A card scanned at the door: the student is marked present in the group's session today.</summary>
    [HttpPost("groups/{id:int}/scan")]
    public async Task<ActionResult<ScanResult>> Scan(int id, ScanRequest request, CancellationToken cancellationToken) =>
        FromResult(await attendance.ScanAsync(id, request.Code, cancellationToken));

    /// <summary>The student's attendance card; a code is given the first time.</summary>
    [HttpGet("students/{id:int}/card")]
    public async Task<ActionResult<StudentCard>> Card(int id, CancellationToken cancellationToken) =>
        FromResult(await cards.CardAsync(id, renew: false, cancellationToken));

    /// <summary>A new code for a lost card: the old card stops working.</summary>
    [HttpPost("students/{id:int}/card/renew")]
    public async Task<ActionResult<StudentCard>> RenewCard(int id, CancellationToken cancellationToken) =>
        FromResult(await cards.CardAsync(id, renew: true, cancellationToken));

    /// <summary>Cards for every student in the group today, to print them together.</summary>
    [HttpGet("groups/{id:int}/cards")]
    public async Task<ActionResult<IReadOnlyList<StudentCard>>> GroupCards(int id, CancellationToken cancellationToken) =>
        FromResult(await cards.GroupCardsAsync(id, cancellationToken));

    [HttpGet("students/{id:int}/attendance")]
    public async Task<ActionResult<IReadOnlyList<StudentAttendanceItem>>> ForStudent(int id, CancellationToken cancellationToken) =>
        FromResult(await attendance.ForStudentAsync(id, cancellationToken));
}

public sealed record ScanRequest(string? Code);
