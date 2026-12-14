using EduCore.Api.Features;
using EduCore.Domain.Expenses;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Expenses;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Expenses and the month's profit: managers only, money out is not staff work.</summary>
[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Manager)]
[RequireFeature(FeatureKeys.Expenses)]
public sealed class ExpensesController(ExpenseService expenses) : EduCoreControllerBase
{
    [HttpGet("expenses")]
    public async Task<ActionResult<ExpensePage>> List(
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] ExpenseCategory? category,
        [FromQuery] bool includeVoided = true,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = ExpenseQuery.DefaultPageSize,
        CancellationToken cancellationToken = default)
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

        return await expenses.ListAsync(new ExpenseQuery(start, end, category, includeVoided, page, pageSize), cancellationToken);
    }

    [HttpGet("expenses/{id:int}")]
    public async Task<ActionResult<ExpenseView>> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await expenses.GetAsync(id, cancellationToken));

    [HttpPost("expenses")]
    public async Task<ActionResult<ExpenseView>> Create(ExpenseInput request, CancellationToken cancellationToken) =>
        FromResult(await expenses.CreateAsync(request, CurrentActor(), cancellationToken), created: true);

    [HttpPost("expenses/{id:int}/void")]
    public async Task<ActionResult<ExpenseView>> Void(int id, VoidInput request, CancellationToken cancellationToken) =>
        FromResult(await expenses.VoidAsync(id, request, CurrentActor(), cancellationToken));

    [HttpGet("reports/profit")]
    public async Task<ActionResult<ProfitReport>> Profit([FromQuery] string? month, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await expenses.ProfitAsync(value, cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);
}
