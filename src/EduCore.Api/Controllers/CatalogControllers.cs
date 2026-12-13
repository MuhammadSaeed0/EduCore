using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

public sealed record GradeRequest(string? Name, int SortOrder);

public sealed record SubjectRequest(string? Name);

/// <summary>The centre's grades. Staff read; managers change.</summary>
[ApiController]
[Route("api/grades")]
[Authorize(Roles = Roles.Staff)]
public sealed class GradesController(CatalogService catalog) : EduCoreControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<GradeView>> List([FromQuery] bool includeArchived, CancellationToken cancellationToken) =>
        catalog.ListGradesAsync(includeArchived, cancellationToken);

    [HttpPost]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<GradeView>> Create(GradeRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveGradeAsync(null, request?.Name, request?.SortOrder ?? 0, cancellationToken), created: true);

    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<GradeView>> Update(int id, GradeRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveGradeAsync(id, request?.Name, request?.SortOrder ?? 0, cancellationToken));

    [HttpPost("{id:int}/archive")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<GradeView>> Archive(int id, CancellationToken cancellationToken) =>
        FromResult(await catalog.SetGradeActiveAsync(id, false, cancellationToken));

    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<GradeView>> Restore(int id, CancellationToken cancellationToken) =>
        FromResult(await catalog.SetGradeActiveAsync(id, true, cancellationToken));
}

/// <summary>The centre's subjects. Staff read; managers change.</summary>
[ApiController]
[Route("api/subjects")]
[Authorize(Roles = Roles.Staff)]
public sealed class SubjectsController(CatalogService catalog) : EduCoreControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<SubjectView>> List([FromQuery] bool includeArchived, CancellationToken cancellationToken) =>
        catalog.ListSubjectsAsync(includeArchived, cancellationToken);

    [HttpPost]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<SubjectView>> Create(SubjectRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveSubjectAsync(null, request?.Name, cancellationToken), created: true);

    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<SubjectView>> Update(int id, SubjectRequest request, CancellationToken cancellationToken) =>
        FromResult(await catalog.SaveSubjectAsync(id, request?.Name, cancellationToken));

    [HttpPost("{id:int}/archive")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<SubjectView>> Archive(int id, CancellationToken cancellationToken) =>
        FromResult(await catalog.SetSubjectActiveAsync(id, false, cancellationToken));

    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<SubjectView>> Restore(int id, CancellationToken cancellationToken) =>
        FromResult(await catalog.SetSubjectActiveAsync(id, true, cancellationToken));
}
