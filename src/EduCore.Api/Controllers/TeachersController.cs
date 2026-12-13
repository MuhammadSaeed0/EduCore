using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>The centre's teachers. Staff read; managers change.</summary>
[ApiController]
[Route("api/teachers")]
[Authorize(Roles = Roles.Staff)]
public sealed class TeachersController(TeacherService teachers) : EduCoreControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<TeacherView>> List([FromQuery] bool includeArchived, CancellationToken cancellationToken) =>
        teachers.ListAsync(includeArchived, cancellationToken);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<TeacherView>> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await teachers.GetAsync(id, cancellationToken));

    [HttpPost]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<TeacherView>> Create(TeacherInput request, CancellationToken cancellationToken) =>
        FromResult(await teachers.SaveAsync(null, request, cancellationToken), created: true);

    [HttpPut("{id:int}")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<TeacherView>> Update(int id, TeacherInput request, CancellationToken cancellationToken) =>
        FromResult(await teachers.SaveAsync(id, request, cancellationToken));

    [HttpPost("{id:int}/archive")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<TeacherView>> Archive(int id, CancellationToken cancellationToken) =>
        FromResult(await teachers.SetActiveAsync(id, false, cancellationToken));

    [HttpPost("{id:int}/restore")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<TeacherView>> Restore(int id, CancellationToken cancellationToken) =>
        FromResult(await teachers.SetActiveAsync(id, true, cancellationToken));
}
