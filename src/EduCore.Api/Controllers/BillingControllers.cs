using EduCore.Domain.Billing;
using EduCore.Api.Features;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Monthly charges. Staff read; managers generate months and set discounts.</summary>
[ApiController]
[Route("api/charges")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Billing)]
public sealed class ChargesController(ChargeService charges) : EduCoreControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ChargePage>> List(
        [FromQuery] string? month,
        [FromQuery] int? groupId,
        [FromQuery] int? studentId,
        [FromQuery] ChargeStatusFilter status = ChargeStatusFilter.All,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = ChargeQuery.DefaultPageSize,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        DateOnly? monthStart = null;
        if (month is not null)
        {
            if (!TryParseMonth(month, out var value))
            {
                return Invalid("month", ErrorCodes.OutOfRange);
            }

            monthStart = value;
        }

        return await charges.ListAsync(new ChargeQuery(monthStart, groupId, studentId, status, page, pageSize, search), cancellationToken);
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ChargeView>> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await charges.GetAsync(id, cancellationToken));

    [HttpPost("generate")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<GenerateResult>> Generate([FromQuery] string? month, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await charges.GenerateAsync(value, cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);

    [HttpPut("{id:int}/discount")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<ChargeView>> Discount(int id, DiscountInput request, CancellationToken cancellationToken) =>
        FromResult(await charges.SetDiscountAsync(id, request, cancellationToken));
}

/// <summary>Payments. Staff record and read them; only managers void.</summary>
[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Billing)]
public sealed class PaymentsController(PaymentService payments) : EduCoreControllerBase
{
    [HttpGet("payments")]
    public async Task<ActionResult<PaymentPage>> List(
        [FromQuery] int? studentId,
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] bool includeVoided = true,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = PaymentQuery.DefaultPageSize,
        [FromQuery] string? search = null,
        [FromQuery] int? recordedBy = null,
        [FromQuery] int? method = null,
        CancellationToken cancellationToken = default)
    {
        if (method is { } m && !Enum.IsDefined((PaymentMethod)m))
        {
            return Invalid("method", ErrorCodes.OutOfRange);
        }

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

        return await payments.ListAsync(new PaymentQuery(studentId, start, end, includeVoided, page, pageSize, search, recordedBy, (PaymentMethod?)method), cancellationToken);
    }

    [HttpGet("payments/{id:int}")]
    public async Task<ActionResult<PaymentView>> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await payments.GetAsync(id, cancellationToken));

    [HttpPost("payments")]
    public async Task<ActionResult<PaymentView>> Create(PaymentInput request, CancellationToken cancellationToken) =>
        FromResult(await payments.CreateAsync(request, CurrentActor(), cancellationToken), created: true);

    [HttpPost("payments/{id:int}/void")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<PaymentView>> Void(int id, VoidInput request, CancellationToken cancellationToken) =>
        FromResult(await payments.VoidAsync(id, request, CurrentActor(), cancellationToken));

    [HttpGet("students/{id:int}/balance")]
    public async Task<ActionResult<StudentBalance>> Balance(int id, CancellationToken cancellationToken) =>
        FromResult(await payments.BalanceAsync(id, cancellationToken));

    /// <summary>What the student's family owes up to this month, to print for the guardian.</summary>
    [HttpGet("students/{id:int}/family-statement")]
    public async Task<ActionResult<FamilyStatement>> FamilyStatement(int id, CancellationToken cancellationToken) =>
        FromResult(await payments.FamilyStatementAsync(id, cancellationToken));
}

/// <summary>Billing reports. Staff see who owes money; only managers see the month's totals.</summary>
[ApiController]
[Route("api/reports")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Billing)]
public sealed class ReportsController(BillingReportService reports, FeatureService features) : EduCoreControllerBase
{
    /// <summary>One day's cash (default today). Managers also see expenses and payouts, each when its feature is on.</summary>
    [HttpGet("daily")]
    public async Task<ActionResult<DailyCashReport>> Daily([FromQuery] string? date, CancellationToken cancellationToken)
    {
        DateOnly? day = null;
        if (date is not null)
        {
            if (!TryParseDate(date, out var value))
            {
                return Invalid("date", ErrorCodes.OutOfRange);
            }

            day = value;
        }

        var manager = User.IsInRole(Roles.Manager);
        var withExpenses = manager && await features.IsEnabledAsync(FeatureKeys.Expenses, cancellationToken);
        var withPayouts = manager && await features.IsEnabledAsync(FeatureKeys.TeacherPayroll, cancellationToken);
        return FromResult(await reports.DailyAsync(day, withExpenses, withPayouts, cancellationToken));
    }

    [HttpGet("overdue")]
    public Task<PagedResult<OverdueItem>> Overdue(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = BillingReportService.DefaultPageSize,
        [FromQuery] int minAge = 0,
        CancellationToken cancellationToken = default) =>
        reports.OverdueAsync(page, pageSize, minAge, cancellationToken);

    [HttpGet("overdue/aging")]
    public Task<AgingSummary> Aging(CancellationToken cancellationToken) => reports.AgingAsync(cancellationToken);

    [HttpGet("monthly")]
    [RequireFeature(FeatureKeys.MonthlyReport)]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<MonthlyReport>> Monthly([FromQuery] string? month, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await reports.MonthlyAsync(value, cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);
}
