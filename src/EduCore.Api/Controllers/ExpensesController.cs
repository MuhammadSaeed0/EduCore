using EduCore.Api.Auth;
using EduCore.Api.Features;
using EduCore.Domain.Expenses;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Expenses;
using EduCore.Infrastructure.Exports;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static EduCore.Infrastructure.Exports.CsvSheet;

namespace EduCore.Api.Controllers;

/// <summary>
/// Expenses and the month's profit: money out is not front-desk work, so each needs its permission
/// (expenses, or the finance reports for the profit). Managers have both.
/// </summary>
[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Expenses)]
public sealed class ExpensesController(ExpenseService expenses) : EduCoreControllerBase
{
    [HttpGet("expenses")]
    [RequirePermission(StaffRights.Expenses)]
    public async Task<ActionResult<ExpensePage>> List(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] ExpenseCategory? category,
        [FromQuery] bool includeVoided = true,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = ExpenseQuery.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        if (ReadPeriod(from, to, out var start, out var end) is { } error)
        {
            return error;
        }

        return await expenses.ListAsync(new ExpenseQuery(start, end, category, includeVoided, page, pageSize), cancellationToken);
    }

    /// <summary>Every expense the list's filters match, as a CSV file for Excel.</summary>
    [HttpPost("expenses/export")]
    [RequirePermission(StaffRights.Expenses)]
    [EnableRateLimiting(AuthSetup.ListExportRateLimitPolicy)]
    public async Task<ActionResult> Export(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] ExpenseCategory? category,
        [FromServices] ListExport export,
        [FromQuery] bool includeVoided = true,
        CancellationToken cancellationToken = default)
    {
        if (ReadPeriod(from, to, out var start, out var end) is { } error)
        {
            return error;
        }

        var list = await expenses.ListAllAsync(new ExpenseQuery(start, end, category, includeVoided), cancellationToken);
        if (list.Total > ExportLimits.MaxRows)
        {
            return TooManyRows();
        }

        var sheet = new CsvSheet("الرقم", "التاريخ", "البند", "المبلغ", "الوصف", "سجله", "الحالة", "سبب الإلغاء");
        foreach (var e in list.Items)
        {
            sheet.Add(
                Number(e.Number), Date(e.SpentOn), Text(ExportNames.Category(e.Category)), Money(e.AmountPiasters), Text(e.Description),
                Text(e.RecordedByName), Text(e.IsVoided ? "ملغى" : "ساري"), Text(e.VoidReason));
        }

        return await CsvAsync(export, ExportLists.Expenses, new { from, to, category, includeVoided }, sheet, cancellationToken);
    }

    [HttpGet("expenses/{id:int}")]
    [RequirePermission(StaffRights.Expenses)]
    public async Task<ActionResult<ExpenseView>> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await expenses.GetAsync(id, cancellationToken));

    [HttpPost("expenses")]
    [RequirePermission(StaffRights.Expenses)]
    public async Task<ActionResult<ExpenseView>> Create(ExpenseInput request, CancellationToken cancellationToken) =>
        FromResult(await expenses.CreateAsync(request, CurrentActor(), cancellationToken), created: true);

    [HttpPost("expenses/{id:int}/void")]
    [RequirePermission(StaffRights.Expenses)]
    public async Task<ActionResult<ExpenseView>> Void(int id, VoidInput request, CancellationToken cancellationToken) =>
        FromResult(await expenses.VoidAsync(id, request, CurrentActor(), cancellationToken));

    [HttpGet("reports/profit")]
    [RequirePermission(StaffRights.FinanceReports)]
    public async Task<ActionResult<ProfitReport>> Profit([FromQuery] string? month, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await expenses.ProfitAsync(value, cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);
}
