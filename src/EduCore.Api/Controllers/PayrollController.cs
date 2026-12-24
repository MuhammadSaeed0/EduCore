using EduCore.Api.Auth;
using EduCore.Api.Features;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Exports;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Payroll;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static EduCore.Infrastructure.Exports.CsvSheet;

namespace EduCore.Api.Controllers;

/// <summary>Teacher pay: rules per group, the monthly statement and payouts. Managers only.</summary>
[ApiController]
[Route("api/payroll")]
[Authorize(Roles = Roles.Manager)]
[RequireFeature(FeatureKeys.TeacherPayroll)]
public sealed class PayrollController(PayrollService payroll, CentreClock clock) : EduCoreControllerBase
{
    /// <summary>Each group's rule as of the month (default: the current month).</summary>
    [HttpGet("rules")]
    public async Task<ActionResult<IReadOnlyList<GroupPayRuleItem>>> Rules([FromQuery] string? month, CancellationToken cancellationToken)
    {
        if (month is null)
        {
            return Ok(await payroll.RulesAsync(clock.Today, cancellationToken));
        }

        return TryParseMonth(month, out var value)
            ? Ok(await payroll.RulesAsync(value, cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);
    }

    [HttpPut("rules/{groupId:int}")]
    public async Task<ActionResult<GroupPayRuleItem>> SetRule(int groupId, PayRuleInput request, CancellationToken cancellationToken) =>
        FromResult(await payroll.SetRuleAsync(groupId, request, cancellationToken));

    /// <summary>Cancels the group's rule change set ahead for a later month (yyyy-MM).</summary>
    [HttpDelete("rules/{groupId:int}/{month}")]
    public async Task<ActionResult<GroupPayRuleItem>> CancelChange(int groupId, string month, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await payroll.CancelChangeAsync(groupId, value, cancellationToken))
            : Invalid("from", ErrorCodes.OutOfRange);

    [HttpGet]
    public async Task<ActionResult<PayrollStatement>> Statement([FromQuery] string? month, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await payroll.StatementAsync(value, cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);

    /// <summary>The month's statement as a CSV file for Excel: one row per group, then each teacher's total.</summary>
    [HttpPost("export")]
    [EnableRateLimiting(AuthSetup.ListExportRateLimitPolicy)]
    public async Task<ActionResult> Export([FromQuery] string? month, [FromServices] ListExport export, CancellationToken cancellationToken)
    {
        if (!TryParseMonth(month, out var value))
        {
            return Invalid("month", ErrorCodes.OutOfRange);
        }

        var result = await payroll.StatementAsync(value, cancellationToken);
        if (result.Value is not { } statement)
        {
            return FromResult(result).Result!;
        }

        if (statement.Teachers.Sum(t => t.Lines.Count + 1) > ExportLimits.MaxRows)
        {
            return TooManyRows();
        }

        var sheet = new CsvSheet(
            "المدرس", "المجموعة", "الشهر", "طريقة الحساب", "عدد الاشتراكات", "المحصل", "عدد الحصص", "المستحق", "المصروف", "الباقي");
        foreach (var t in statement.Teachers)
        {
            foreach (var line in t.Lines)
            {
                sheet.Add(
                    Text(t.TeacherName), Text(line.GroupName), Month(statement.Month), Text(ExportNames.Rule(line.Rule)), Number(line.Charges),
                    Money(line.CollectedPiasters), Number(line.Sessions), Money(line.DuePiasters), "", "");
            }

            sheet.Add(
                Text(t.TeacherName), Text("الإجمالي"), Month(statement.Month), "", "", "", "",
                Money(t.DuePiasters), Money(t.PaidPiasters), Money(t.RemainingPiasters));
        }

        return await CsvAsync(export, ExportLists.Payroll, new { month }, sheet, cancellationToken);
    }

    [HttpGet("payouts")]
    public async Task<ActionResult<PagedResult<PayoutView>>> Payouts(
        [FromQuery] string? month,
        [FromQuery] int? teacherId,
        [FromQuery] bool includeVoided = true,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PayoutQuery.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        DateOnly? start = null;
        if (month is not null)
        {
            if (!TryParseMonth(month, out var value))
            {
                return Invalid("month", ErrorCodes.OutOfRange);
            }

            start = value;
        }

        return await payroll.PayoutsAsync(new PayoutQuery(start, teacherId, includeVoided, page, pageSize), cancellationToken);
    }

    [HttpGet("payouts/{id:int}")]
    public async Task<ActionResult<PayoutView>> Payout(int id, CancellationToken cancellationToken) =>
        FromResult(await payroll.PayoutAsync(id, cancellationToken));

    [HttpPost("payouts")]
    public async Task<ActionResult<PayoutView>> Pay(PayoutInput request, CancellationToken cancellationToken) =>
        FromResult(await payroll.PayAsync(request, CurrentActor(), cancellationToken), created: true);

    [HttpPost("payouts/{id:int}/void")]
    public async Task<ActionResult<PayoutView>> Void(int id, VoidInput request, CancellationToken cancellationToken) =>
        FromResult(await payroll.VoidPayoutAsync(id, request, CurrentActor(), cancellationToken));
}
