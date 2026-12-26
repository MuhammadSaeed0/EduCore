using EduCore.Api.Auth;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// Cancelled and make-up sessions. All staff see them; changing them, and telling the guardians,
/// needs the groups permission. A teacher reads their own groups' through <c>/api/teacher</c>.
/// </summary>
[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Staff)]
public sealed class SessionChangesController(SessionChangeService changes) : EduCoreControllerBase
{
    [HttpGet("session-changes")]
    public async Task<ActionResult<IReadOnlyList<SessionChangeView>>> List(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? groupId, CancellationToken cancellationToken) =>
        ReadPeriod(from, to, out var start, out var end) is { } invalid
            ? invalid
            : Ok(await changes.ListAsync(start, end, groupId, cancellationToken: cancellationToken));

    [HttpPost("groups/{id:int}/session-changes/cancel")]
    [RequirePermission(StaffRights.Groups)]
    public async Task<ActionResult<SessionChangeView>> Cancel(int id, CancelSessionInput request, CancellationToken cancellationToken) =>
        FromResult(await changes.CancelAsync(id, request, CurrentActor(), cancellationToken), created: true);

    /// <summary>Saved, or answered with the sessions the teacher already has then (send again with <c>allowClash</c>).</summary>
    [HttpPost("groups/{id:int}/session-changes/make-up")]
    [RequirePermission(StaffRights.Groups)]
    public async Task<ActionResult<MakeUpResult>> MakeUp(int id, MakeUpInput request, CancellationToken cancellationToken) =>
        FromResult(await changes.MakeUpAsync(id, request, CurrentActor(), cancellationToken));

    [HttpDelete("groups/{id:int}/session-changes/{changeId:int}")]
    [RequirePermission(StaffRights.Groups)]
    public async Task<ActionResult<SessionChangeView>> Undo(int id, int changeId, CancellationToken cancellationToken) =>
        FromResult(await changes.UndoAsync(id, changeId, cancellationToken));

    /// <summary>The WhatsApp message for each family of the group; staff open and send them one by one.</summary>
    [HttpGet("groups/{id:int}/session-changes/{changeId:int}/messages")]
    [RequirePermission(StaffRights.Groups)]
    public async Task<ActionResult<IReadOnlyList<SessionChangeMessage>>> Messages(int id, int changeId, CancellationToken cancellationToken) =>
        FromResult(await changes.MessagesAsync(id, changeId, cancellationToken));
}
