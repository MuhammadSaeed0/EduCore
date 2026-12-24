using EduCore.Api.Auth;
using EduCore.Api.Features;
using EduCore.Infrastructure.Exams;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Exams and their results. Managers and employees set exams and enter marks; only managers delete.</summary>
[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Exams)]
public sealed class ExamsController(ExamService exams) : EduCoreControllerBase
{
    [HttpGet("exams")]
    public Task<PagedResult<ExamSummary>> List(
        [FromQuery] int? groupId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = ExamQuery.DefaultPageSize,
        CancellationToken cancellationToken = default) =>
        exams.ListAsync(new ExamQuery(groupId, page, pageSize), cancellationToken);

    [HttpGet("exams/{id:int}")]
    public async Task<ActionResult<ExamSheet>> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await exams.GetAsync(id, cancellationToken));

    [HttpPost("exams")]
    [RequirePermission(StaffRights.Exams)]
    public async Task<ActionResult<ExamSheet>> Create(ExamInput request, CancellationToken cancellationToken) =>
        FromResult(await exams.CreateAsync(request, cancellationToken), created: true);

    [HttpPut("exams/{id:int}")]
    [RequirePermission(StaffRights.Exams)]
    public async Task<ActionResult<ExamSheet>> Update(int id, ExamInput request, CancellationToken cancellationToken) =>
        FromResult(await exams.UpdateAsync(id, request, cancellationToken));

    [HttpDelete("exams/{id:int}")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var result = await exams.DeleteAsync(id, cancellationToken);
        return result.Succeeded ? NoContent() : FromResult(result).Result!;
    }

    [HttpPut("exams/{id:int}/results")]
    [RequirePermission(StaffRights.Exams)]
    public async Task<ActionResult<ExamSheet>> SaveResults(int id, ExamResultsInput request, CancellationToken cancellationToken) =>
        FromResult(await exams.SaveResultsAsync(id, request, cancellationToken));

    [HttpGet("students/{id:int}/exams")]
    public async Task<ActionResult<IReadOnlyList<StudentExamItem>>> ForStudent(int id, CancellationToken cancellationToken) =>
        FromResult(await exams.ForStudentAsync(id, cancellationToken));
}
