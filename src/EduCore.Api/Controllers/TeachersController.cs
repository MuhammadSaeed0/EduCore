using EduCore.Api.Features;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Features;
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

    // The teacher's own sign-in account (managers only).

    [HttpGet("{id:int}/account")]
    [RequireFeature(FeatureKeys.TeacherAccounts)]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<TeacherAccountView>> Account(int id, [FromServices] TeacherAccountService accounts, CancellationToken cancellationToken) =>
        FromResult(await accounts.GetAsync(id, cancellationToken));

    [HttpPost("{id:int}/account")]
    [RequireFeature(FeatureKeys.TeacherAccounts)]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<TeacherAccountView>> CreateAccount(
        int id, TeacherAccountInput request, [FromServices] TeacherAccountService accounts, CancellationToken cancellationToken) =>
        FromResult(await accounts.CreateAsync(id, request, CurrentActor().UserId, cancellationToken), created: true);

    [HttpPut("{id:int}/account/active")]
    [RequireFeature(FeatureKeys.TeacherAccounts)]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<TeacherAccountView>> SetAccountActive(
        int id, StaffActiveInput request, [FromServices] TeacherAccountService accounts, CancellationToken cancellationToken) =>
        FromResult(await accounts.SetActiveAsync(id, request, CurrentActor().UserId, cancellationToken));

    /// <summary>The only time the temporary password is shown.</summary>
    [HttpPost("{id:int}/account/password")]
    [RequireFeature(FeatureKeys.TeacherAccounts)]
    [Authorize(Roles = Roles.Manager)]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<TemporaryPassword>> ResetAccountPassword(
        int id, [FromServices] TeacherAccountService accounts, CancellationToken cancellationToken) =>
        FromResult(await accounts.ResetPasswordAsync(id, CurrentActor().UserId, cancellationToken));

    [HttpPut("{id:int}/account/phones")]
    [RequireFeature(FeatureKeys.TeacherAccounts)]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<TeacherAccountView>> SetAccountPhones(
        int id, TeacherPhonesInput request, [FromServices] TeacherAccountService accounts, CancellationToken cancellationToken) =>
        FromResult(await accounts.SetPhonesAsync(id, request, CurrentActor().UserId, cancellationToken));

    [HttpDelete("{id:int}/account")]
    [RequireFeature(FeatureKeys.TeacherAccounts)]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<TeacherAccountView>> DeleteAccount(
        int id, [FromServices] TeacherAccountService accounts, CancellationToken cancellationToken) =>
        FromResult(await accounts.DeleteAsync(id, CurrentActor().UserId, cancellationToken));
}
