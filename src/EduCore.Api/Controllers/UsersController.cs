using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Staff accounts of the current centre. Managers only; never their own account.</summary>
[ApiController]
[Route("api/users")]
[Authorize(Roles = Roles.Manager)]
public sealed class UsersController(StaffService staff) : EduCoreControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<StaffView>> List(CancellationToken cancellationToken) => staff.ListAsync(cancellationToken);

    [HttpPost]
    public async Task<ActionResult<StaffView>> Add(NewStaffInput request, CancellationToken cancellationToken) =>
        FromResult(await staff.AddAsync(request, CurrentActor().UserId, cancellationToken), created: true);

    [HttpPut("{id:int}")]
    public async Task<ActionResult<StaffView>> Update(int id, StaffDetailsInput request, CancellationToken cancellationToken) =>
        FromResult(await staff.UpdateAsync(id, request, CurrentActor().UserId, cancellationToken));

    [HttpDelete("{id:int}")]
    public async Task<ActionResult<StaffView>> Delete(int id, CancellationToken cancellationToken) =>
        FromResult(await staff.DeleteAsync(id, CurrentActor().UserId, cancellationToken));

    [HttpPut("{id:int}/role")]
    public async Task<ActionResult<StaffView>> SetRole(int id, StaffRoleInput request, CancellationToken cancellationToken) =>
        FromResult(await staff.SetRoleAsync(id, request, CurrentActor().UserId, cancellationToken));

    [HttpPut("{id:int}/active")]
    public async Task<ActionResult<StaffView>> SetActive(int id, StaffActiveInput request, CancellationToken cancellationToken) =>
        FromResult(await staff.SetActiveAsync(id, request, CurrentActor().UserId, cancellationToken));

    [HttpPut("{id:int}/permissions")]
    public async Task<ActionResult<StaffView>> SetPermissions(int id, StaffPermissionsInput request, CancellationToken cancellationToken) =>
        FromResult(await staff.SetPermissionsAsync(id, request, CurrentActor().UserId, cancellationToken));

    [HttpPut("{id:int}/password")]
    public async Task<ActionResult<StaffView>> SetPassword(int id, StaffPasswordInput request, CancellationToken cancellationToken) =>
        FromResult(await staff.SetPasswordAsync(id, request, CurrentActor().UserId, cancellationToken));
}
