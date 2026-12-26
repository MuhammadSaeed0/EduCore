using EduCore.Domain.Billing;
using EduCore.Api.Auth;
using EduCore.Api.Features;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Exports;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static EduCore.Infrastructure.Exports.CsvSheet;

namespace EduCore.Api.Controllers;

/// <summary>Monthly charges. Staff read; managers generate months; discounts need their permission.</summary>
[ApiController]
[Route("api/charges")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Billing)]
public sealed class ChargesController(ChargeService charges, SiblingDiscountService siblings) : EduCoreControllerBase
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
        CancellationToken cancellationToken = default) =>
        ReadOptionalMonth(month, out var monthStart) ??
        (ActionResult<ChargePage>)await charges.ListAsync(new ChargeQuery(monthStart, groupId, studentId, status, page, pageSize, search), cancellationToken);

    /// <summary>Every charge the list's filters match, as a CSV file for Excel. Money lists need the finance reports permission.</summary>
    [HttpPost("export")]
    [RequirePermission(StaffRights.FinanceReports)]
    [EnableRateLimiting(AuthSetup.ListExportRateLimitPolicy)]
    public async Task<ActionResult> Export(
        [FromQuery] string? month,
        [FromQuery] int? groupId,
        [FromQuery] int? studentId,
        [FromServices] ListExport export,
        [FromQuery] ChargeStatusFilter status = ChargeStatusFilter.All,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        if (ReadOptionalMonth(month, out var monthStart) is { } error)
        {
            return error;
        }

        var list = await charges.ListAllAsync(new ChargeQuery(monthStart, groupId, studentId, status, Search: search), cancellationToken);
        if (list.Total > ExportLimits.MaxRows)
        {
            return TooManyRows();
        }

        var sheet = new CsvSheet("الطالب", "المجموعة", "الشهر", "الاشتراك", "الخصم", "سبب الخصم", "الصافي", "المدفوع", "الباقي");
        foreach (var c in list.Items)
        {
            sheet.Add(
                Text(c.StudentName), Text(c.GroupName), Month(c.Month), Money(c.AmountPiasters), Money(c.DiscountPiasters),
                Text(c.DiscountReason), Money(c.NetPiasters), Money(c.PaidPiasters), Money(c.RemainingPiasters));
        }

        return await CsvAsync(export, ExportLists.Charges, new { month, groupId, studentId, status, search }, sheet, cancellationToken);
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

    /// <summary>The siblings discount given when a month's charges are made.</summary>
    [HttpGet("sibling-discount")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<SiblingDiscountRule>> SiblingDiscount(CancellationToken cancellationToken) =>
        await siblings.GetAsync(cancellationToken);

    [HttpPut("sibling-discount")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<SiblingDiscountRule>> SetSiblingDiscount(SiblingDiscountRule request, CancellationToken cancellationToken) =>
        FromResult(await siblings.SetAsync(request, cancellationToken));

    /// <summary>Takes one student out of the siblings discount, or back in.</summary>
    [HttpPut("/api/students/{id:int}/sibling-discount")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<SiblingDiscountStudentInput>> SetStudentSiblingDiscount(
        int id, SiblingDiscountStudentInput request, CancellationToken cancellationToken) =>
        FromResult(await siblings.SetStudentAsync(id, request, cancellationToken));

    [HttpPut("{id:int}/discount")]
    [RequirePermission(StaffRights.Discounts)]
    public async Task<ActionResult<ChargeView>> Discount(int id, DiscountInput request, CancellationToken cancellationToken) =>
        FromResult(await charges.SetDiscountAsync(id, request, cancellationToken));
}

/// <summary>Payments. Staff read them; recording and voiding each need their permission; refunds are for managers.</summary>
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
        if (ReadPaymentFilters(from, to, method, out var start, out var end) is { } error)
        {
            return error;
        }

        return await payments.ListAsync(new PaymentQuery(studentId, start, end, includeVoided, page, pageSize, search, recordedBy, (PaymentMethod?)method), cancellationToken);
    }

    /// <summary>Every payment the list's filters match, as a CSV file for Excel. Money lists need the finance reports permission.</summary>
    [HttpPost("payments/export")]
    [RequirePermission(StaffRights.FinanceReports)]
    [EnableRateLimiting(AuthSetup.ListExportRateLimitPolicy)]
    public async Task<ActionResult> Export(
        [FromQuery] int? studentId,
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromServices] ListExport export,
        [FromQuery] bool includeVoided = true,
        [FromQuery] string? search = null,
        [FromQuery] int? recordedBy = null,
        [FromQuery] int? method = null,
        CancellationToken cancellationToken = default)
    {
        if (ReadPaymentFilters(from, to, method, out var start, out var end) is { } error)
        {
            return error;
        }

        var list = await payments.ListAllAsync(
            new PaymentQuery(studentId, start, end, includeVoided, Search: search, RecordedBy: recordedBy, Method: (PaymentMethod?)method), cancellationToken);
        if (list.Total > ExportLimits.MaxRows)
        {
            return TooManyRows();
        }

        var sheet = new CsvSheet("رقم الإيصال", "التاريخ", "الطالب", "المبلغ", "طريقة الدفع", "استلمها", "الحالة", "المردود منها");
        foreach (var p in list.Items)
        {
            sheet.Add(
                Number(p.ReceiptNumber), Date(p.PaidOn), Text(p.StudentName), Money(p.AmountPiasters), Text(ExportNames.Method(p.Method)),
                Text(p.RecordedByName), Text(p.IsVoided ? "ملغاة" : "سارية"), Money(p.RefundedPiasters));
        }

        return await CsvAsync(export, ExportLists.Payments, new { studentId, from, to, includeVoided, search, recordedBy, method }, sheet, cancellationToken);
    }

    private ActionResult? ReadPaymentFilters(string? from, string? to, int? method, out DateOnly? start, out DateOnly? end)
    {
        if (method is { } m && !Enum.IsDefined((PaymentMethod)m))
        {
            start = end = null;
            return Invalid("method", ErrorCodes.OutOfRange);
        }

        return ReadPeriod(from, to, out start, out end);
    }

    [HttpGet("payments/{id:int}")]
    public async Task<ActionResult<PaymentView>> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await payments.GetAsync(id, cancellationToken));

    [HttpPost("payments")]
    [RequirePermission(StaffRights.RecordPayments)]
    public async Task<ActionResult<PaymentView>> Create(PaymentInput request, CancellationToken cancellationToken) =>
        FromResult(await payments.CreateAsync(request, CurrentActor(), cancellationToken), created: true);

    [HttpPost("payments/{id:int}/void")]
    [RequirePermission(StaffRights.VoidReceipts)]
    public async Task<ActionResult<PaymentView>> Void(int id, VoidInput request, CancellationToken cancellationToken) =>
        FromResult(await payments.VoidAsync(id, request, CurrentActor(), cancellationToken));

    /// <summary>Gives part of a payment back. Managers only: money going out is not one of the employee permissions.</summary>
    [HttpPost("payments/{id:int}/refunds")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<PaymentView>> Refund(int id, RefundInput request, CancellationToken cancellationToken) =>
        FromResult(await payments.RefundAsync(id, request, CurrentActor(), cancellationToken));

    [HttpGet("students/{id:int}/balance")]
    public async Task<ActionResult<StudentBalance>> Balance(int id, CancellationToken cancellationToken) =>
        FromResult(await payments.BalanceAsync(id, cancellationToken));

    /// <summary>What the student's family owes up to this month, to print for the guardian.</summary>
    [HttpGet("students/{id:int}/family-statement")]
    public async Task<ActionResult<FamilyStatement>> FamilyStatement(int id, CancellationToken cancellationToken) =>
        FromResult(await payments.FamilyStatementAsync(id, cancellationToken));
}

/// <summary>Billing reports. Staff see who owes money; the month's totals need the finance reports permission.</summary>
[ApiController]
[Route("api/reports")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Billing)]
public sealed class ReportsController(BillingReportService reports, FeatureService features, StaffAccess access) : EduCoreControllerBase
{
    /// <summary>One day's cash (default today). With the finance reports permission also expenses and payouts, each when its feature is on.</summary>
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

        var finance = await access.HasAsync(StaffRights.FinanceReports, cancellationToken);
        var withExpenses = finance && await features.IsEnabledAsync(FeatureKeys.Expenses, cancellationToken);
        var withPayouts = finance && await features.IsEnabledAsync(FeatureKeys.TeacherPayroll, cancellationToken);
        return FromResult(await reports.DailyAsync(day, withExpenses, withPayouts, cancellationToken));
    }

    [HttpGet("overdue")]
    public Task<PagedResult<OverdueItem>> Overdue(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = BillingReportService.DefaultPageSize,
        [FromQuery] int minAge = 0,
        CancellationToken cancellationToken = default) =>
        reports.OverdueAsync(page, pageSize, minAge, cancellationToken);

    /// <summary>Everyone the overdue list shows for the age filter, as a CSV file for Excel. Money lists need the finance reports permission.</summary>
    [HttpPost("overdue/export")]
    [RequirePermission(StaffRights.FinanceReports)]
    [EnableRateLimiting(AuthSetup.ListExportRateLimitPolicy)]
    public async Task<ActionResult> ExportOverdue([FromServices] ListExport export, [FromQuery] int minAge = 0, CancellationToken cancellationToken = default)
    {
        var list = await reports.OverdueAllAsync(minAge, cancellationToken);
        if (list.Total > ExportLimits.MaxRows)
        {
            return TooManyRows();
        }

        var sheet = new CsvSheet(
            "الطالب", "الموبايل", "موبايل ولي الأمر", "الصف", "الحالة", "عدد الشهور", "أقدم شهر", "إجمالي المتأخر",
            "هذا الشهر", "متأخر شهر", "متأخر شهرين", "أقدم من شهرين");
        foreach (var o in list.Items)
        {
            sheet.Add(
                Text(o.StudentName), Phone(o.Phone), Phone(o.GuardianPhone), Text(o.GradeName), Text(o.IsActive ? "نشط" : "مؤرشف"),
                Number(o.Months), Month(o.OldestMonth), Money(o.RemainingPiasters), Money(o.ThisMonthPiasters),
                Money(o.OneMonthLatePiasters), Money(o.TwoMonthsLatePiasters), Money(o.OlderPiasters));
        }

        return await CsvAsync(export, ExportLists.Overdue, new { minAge }, sheet, cancellationToken);
    }

    [HttpGet("overdue/aging")]
    public Task<AgingSummary> Aging(CancellationToken cancellationToken) => reports.AgingAsync(cancellationToken);

    [HttpGet("monthly")]
    [RequireFeature(FeatureKeys.MonthlyReport)]
    [RequirePermission(StaffRights.FinanceReports)]
    public async Task<ActionResult<MonthlyReport>> Monthly([FromQuery] string? month, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await reports.MonthlyAsync(value, cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);
}
