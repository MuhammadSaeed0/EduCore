using EduCore.Api.Features;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Messaging;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// Who missed sessions in a month, for the front desk to call or message the guardians. Part of
/// attendance: it needs no billing.
/// </summary>
[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Attendance)]
public sealed class AbsencesController(AbsenceReportService absences, ReminderService reminders, CentreClock clock) : EduCoreControllerBase
{
    /// <summary>The month's absences (default this month), most first.</summary>
    [HttpGet("reports/absences")]
    public async Task<ActionResult<AbsenceReport>> Report(
        [FromQuery] string? month,
        [FromQuery] int? groupId,
        [FromQuery] int minAbsences = AbsenceReportService.DefaultMinAbsences,
        [FromQuery] int consecutive = AbsenceReportService.DefaultConsecutive,
        [FromQuery] bool consecutiveOnly = false,
        CancellationToken cancellationToken = default)
    {
        if (!ReadMonth(month, out var value))
        {
            return Invalid("month", ErrorCodes.OutOfRange);
        }

        if (minAbsences is < 1 or > AbsenceReportService.MaxMinAbsences)
        {
            return Invalid("minAbsences", ErrorCodes.OutOfRange);
        }

        if (consecutive is < 2 or > AbsenceReportService.MaxConsecutive)
        {
            return Invalid("consecutive", ErrorCodes.OutOfRange);
        }

        return await absences.ReportAsync(
            new AbsenceQuery(value, groupId, minAbsences, consecutive, consecutiveOnly), cancellationToken);
    }

    /// <summary>Builds a WhatsApp message about the month's unexcused absences and records it.</summary>
    [HttpPost("students/{id:int}/absence-reminder")]
    public async Task<ActionResult<AbsenceReminder>> Reminder(int id, [FromQuery] string? month, CancellationToken cancellationToken) =>
        ReadMonth(month, out var value)
            ? FromResult(await reminders.PrepareAbsenceAsync(id, value, cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);

    private bool ReadMonth(string? text, out DateOnly month)
    {
        if (text is null)
        {
            month = Months.Start(clock.Today);
            return true;
        }

        return TryParseMonth(text, out month);
    }
}
