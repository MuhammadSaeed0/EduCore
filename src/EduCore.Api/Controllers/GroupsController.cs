using EduCore.Api.Auth;
using EduCore.Api.Features;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

public sealed record EnrollRequest(int StudentId, DateOnly? EnrolledOn);

public sealed record EndEnrollmentRequest(DateOnly? LeftOn);

public sealed record WaitRequest(int StudentId, string? Note);

/// <summary>
/// The centre's groups, their enrollments and waiting lists. Staff read and manage enrollments;
/// managers create, change and archive groups.
/// </summary>
[ApiController]
[Route("api/groups")]
[Authorize(Roles = Roles.Staff)]
public sealed class GroupsController(GroupService groups, EnrollmentService enrollments, WaitingListService waiting) : EduCoreControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<GroupView>> List(
        [FromQuery] int? subjectId, [FromQuery] int? gradeId, [FromQuery] int? teacherId, [FromQuery] bool includeArchived,
        CancellationToken cancellationToken) =>
        groups.ListAsync(new GroupFilter(subjectId, gradeId, teacherId, includeArchived), cancellationToken);

    [HttpGet("{id:int}")]
    public async Task<ActionResult<GroupView>> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await groups.GetAsync(id, cancellationToken));

    [HttpPost]
    [RequirePermission(StaffRights.Groups)]
    public async Task<ActionResult<GroupView>> Create(GroupInput request, CancellationToken cancellationToken) =>
        FromResult(await groups.SaveAsync(null, request, cancellationToken), created: true);

    [HttpPut("{id:int}")]
    [RequirePermission(StaffRights.Groups)]
    public async Task<ActionResult<GroupView>> Update(int id, GroupInput request, CancellationToken cancellationToken) =>
        FromResult(await groups.SaveAsync(id, request, cancellationToken));

    [HttpPost("{id:int}/archive")]
    [RequirePermission(StaffRights.Groups)]
    public async Task<ActionResult<GroupView>> Archive(int id, CancellationToken cancellationToken) =>
        FromResult(await groups.SetActiveAsync(id, false, cancellationToken));

    [HttpPost("{id:int}/restore")]
    [RequirePermission(StaffRights.Groups)]
    public async Task<ActionResult<GroupView>> Restore(int id, CancellationToken cancellationToken) =>
        FromResult(await groups.SetActiveAsync(id, true, cancellationToken));

    [HttpGet("{id:int}/enrollments")]
    public async Task<ActionResult<IReadOnlyList<EnrollmentView>>> Enrollments(
        int id, [FromQuery] bool includeEnded, CancellationToken cancellationToken) =>
        FromResult(await enrollments.ListForGroupAsync(id, includeEnded, cancellationToken));

    [HttpPost("{id:int}/enrollments")]
    [RequirePermission(StaffRights.Students)]
    public async Task<ActionResult<EnrollmentView>> Enroll(int id, EnrollRequest request, CancellationToken cancellationToken) =>
        FromResult(await enrollments.EnrollAsync(id, request?.StudentId ?? 0, request?.EnrolledOn, cancellationToken), created: true);

    [HttpPost("{id:int}/enrollments/{enrollmentId:int}/end")]
    [RequirePermission(StaffRights.Students)]
    public async Task<ActionResult<EnrollmentView>> EndEnrollment(
        int id, int enrollmentId, EndEnrollmentRequest? request, CancellationToken cancellationToken) =>
        FromResult(await enrollments.EndAsync(id, enrollmentId, request?.LeftOn, cancellationToken));

    [HttpGet("{id:int}/waiting")]
    [RequireFeature(FeatureKeys.WaitingList)]
    public async Task<ActionResult<IReadOnlyList<WaitingEntryView>>> Waiting(int id, CancellationToken cancellationToken) =>
        FromResult(await waiting.ListAsync(id, cancellationToken));

    [HttpPost("{id:int}/waiting")]
    [RequireFeature(FeatureKeys.WaitingList)]
    [RequirePermission(StaffRights.Students)]
    public async Task<ActionResult<WaitingEntryView>> Wait(int id, WaitRequest request, CancellationToken cancellationToken) =>
        FromResult(await waiting.AddAsync(id, request?.StudentId ?? 0, request?.Note, CurrentActor(), cancellationToken), created: true);

    [HttpDelete("{id:int}/waiting/{entryId:int}")]
    [RequireFeature(FeatureKeys.WaitingList)]
    [RequirePermission(StaffRights.Students)]
    public async Task<ActionResult<WaitingEntryView>> StopWaiting(int id, int entryId, CancellationToken cancellationToken) =>
        FromResult(await waiting.RemoveAsync(id, entryId, cancellationToken));
}
