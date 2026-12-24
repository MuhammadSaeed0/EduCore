using EduCore.Api.Auth;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Exports;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static EduCore.Infrastructure.Exports.CsvSheet;

namespace EduCore.Api.Controllers;

/// <summary>The centre's students. Staff read, add and edit; managers archive and restore.</summary>
[ApiController]
[Route("api/students")]
[Authorize(Roles = Roles.Staff)]
public sealed class StudentsController(StudentService students, StudentReportService reports, CentreClock clock) : EduCoreControllerBase
{
    [HttpGet]
    public Task<PagedResult<StudentListItem>> List(
        [FromQuery] string? search,
        [FromQuery] int? gradeId,
        [FromQuery] int? groupId,
        [FromQuery] bool includeArchived,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = StudentQuery.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        students.ListAsync(new StudentQuery(search, gradeId, groupId, includeArchived, page, pageSize), cancellationToken);

    /// <summary>Every student the list's filters match, as a CSV file for Excel.</summary>
    [HttpPost("export")]
    [EnableRateLimiting(AuthSetup.ListExportRateLimitPolicy)]
    public async Task<ActionResult> Export(
        [FromQuery] string? search,
        [FromQuery] int? gradeId,
        [FromQuery] int? groupId,
        [FromQuery] bool includeArchived,
        [FromServices] ListExport export,
        CancellationToken cancellationToken = default)
    {
        var list = await students.ListAllAsync(new StudentQuery(search, gradeId, groupId, includeArchived), cancellationToken);
        if (list.Total > ExportLimits.MaxRows)
        {
            return TooManyRows();
        }

        var sheet = new CsvSheet("الاسم", "الموبايل", "الصف", "ولي الأمر", "موبايل ولي الأمر", "المجموعات الحالية", "الحالة");
        foreach (var s in list.Items)
        {
            sheet.Add(
                Text(s.FullName), Phone(s.Phone), Text(s.GradeName), Text(s.GuardianName), Phone(s.GuardianPhone),
                Number(s.ActiveGroups), Text(s.IsActive ? "نشط" : "مؤرشف"));
        }

        return await CsvAsync(export, ExportLists.Students, new { search, gradeId, groupId, includeArchived }, sheet, cancellationToken);
    }

    /// <summary>Students who may be the one about to be added (a warning, never a block).</summary>
    [HttpGet("similar")]
    public Task<IReadOnlyList<SimilarStudent>> Similar([FromQuery] string? fullName, [FromQuery] string? phone, CancellationToken cancellationToken) =>
        students.SimilarAsync(fullName, phone, cancellationToken);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<StudentView>> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await students.GetAsync(id, cancellationToken));

    [HttpPost]
    [RequirePermission(StaffRights.Students)]
    public async Task<ActionResult<StudentView>> Create(StudentInput request, CancellationToken cancellationToken) =>
        FromResult(await students.SaveAsync(null, request, cancellationToken), created: true);

    [HttpPut("{id:int}")]
    [RequirePermission(StaffRights.Students)]
    public async Task<ActionResult<StudentView>> Update(int id, StudentInput request, CancellationToken cancellationToken) =>
        FromResult(await students.SaveAsync(id, request, cancellationToken));

    [HttpPost("{id:int}/archive")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<StudentView>> Archive(int id, CancellationToken cancellationToken) =>
        FromResult(await students.SetActiveAsync(id, false, cancellationToken));

    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<StudentView>> Restore(int id, CancellationToken cancellationToken) =>
        FromResult(await students.SetActiveAsync(id, true, cancellationToken));

    /// <summary>
    /// The month (default this month) for the guardian: attendance, exams and money, each only
    /// when its feature is on.
    /// </summary>
    [HttpGet("{id:int}/monthly-report")]
    public async Task<ActionResult<StudentMonthlyReport>> MonthlyReport(int id, [FromQuery] string? month, CancellationToken cancellationToken)
    {
        var current = Months.Start(clock.Today);
        var value = current;
        if (month is not null && (!TryParseMonth(month, out value) || value < Months.Earliest || value > current))
        {
            return Invalid("month", ErrorCodes.OutOfRange);
        }

        return FromResult(await reports.MonthlyAsync(id, value, cancellationToken));
    }
}
