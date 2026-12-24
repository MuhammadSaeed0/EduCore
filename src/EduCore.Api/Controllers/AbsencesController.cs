using EduCore.Api.Auth;
using EduCore.Api.Features;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Exports;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Messaging;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static EduCore.Infrastructure.Exports.CsvSheet;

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
        CancellationToken cancellationToken = default) =>
        ReadQuery(month, groupId, minAbsences, consecutive, consecutiveOnly, out var query) ??
        (ActionResult<AbsenceReport>)await absences.ReportAsync(query!, cancellationToken);

    /// <summary>The same report, every row, as a CSV file for Excel.</summary>
    [HttpPost("reports/absences/export")]
    [EnableRateLimiting(AuthSetup.ListExportRateLimitPolicy)]
    public async Task<ActionResult> Export(
        [FromQuery] string? month,
        [FromQuery] int? groupId,
        [FromServices] ListExport export,
        [FromQuery] int minAbsences = AbsenceReportService.DefaultMinAbsences,
        [FromQuery] int consecutive = AbsenceReportService.DefaultConsecutive,
        [FromQuery] bool consecutiveOnly = false,
        CancellationToken cancellationToken = default)
    {
        if (ReadQuery(month, groupId, minAbsences, consecutive, consecutiveOnly, out var query) is { } error)
        {
            return error;
        }

        var report = await absences.ReportAsync(query!, cancellationToken);
        if (report.Items.Count > ExportLimits.MaxRows)
        {
            return TooManyRows();
        }

        var sheet = new CsvSheet(
            "الطالب", "الصف", "ولي الأمر", "موبايل ولي الأمر", "الموبايل", "غياب بدون عذر", "غياب بعذر",
            "أطول غياب متتالي", "غياب متتالي", "آخر حضور", "المجموعات");
        foreach (var r in report.Items)
        {
            sheet.Add(
                Text(r.FullName), Text(r.GradeName), Text(r.GuardianName), Phone(r.GuardianPhone), Phone(r.Phone),
                Number(r.Absent), Number(r.Excused), Number(r.LongestRun), YesNo(r.Consecutive), Date(r.LastPresentOn),
                Text(string.Join("، ", r.Groups.Select(g => g.GroupName))));
        }

        return await CsvAsync(
            export, ExportLists.Absences, new { month = query!.Month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), groupId, minAbsences, consecutive, consecutiveOnly }, sheet, cancellationToken);
    }

    private ActionResult? ReadQuery(string? month, int? groupId, int minAbsences, int consecutive, bool consecutiveOnly, out AbsenceQuery? query)
    {
        query = null;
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

        query = new AbsenceQuery(value, groupId, minAbsences, consecutive, consecutiveOnly);
        return null;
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
