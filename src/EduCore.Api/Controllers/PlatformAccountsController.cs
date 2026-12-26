using EduCore.Api.Platform;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// The platform's own accounts (see <see cref="PlatformAccountService"/> for who may change whom).
/// Platform hosts, and accounts with full access (the owner and the full accounts), only.
/// </summary>
[ApiController]
[PlatformOnly]
[Authorize(Roles = Roles.PlatformSuperAdmin)]
[Route("api/platform/accounts")]
public sealed class PlatformAccountsController(PlatformAccountService accounts) : EduCoreControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<PlatformAccountView>> List(CancellationToken cancellationToken) =>
        await accounts.ListAsync(cancellationToken);

    [HttpPost]
    public async Task<ActionResult<PlatformAccountView>> Add(NewPlatformAccountInput request, CancellationToken cancellationToken) =>
        FromResult(await accounts.AddAsync(request, CurrentActor().UserId, cancellationToken), created: true);

    [HttpPut("{id:int}")]
    public async Task<ActionResult<PlatformAccountView>> Update(int id, PlatformAccountInput request, CancellationToken cancellationToken) =>
        FromResult(await accounts.UpdateAsync(id, request, CurrentActor().UserId, cancellationToken));

    /// <summary>The only time the temporary password is shown.</summary>
    [HttpPost("{id:int}/password")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<TemporaryPassword>> ResetPassword(int id, CancellationToken cancellationToken) =>
        FromResult(await accounts.ResetPasswordAsync(id, CurrentActor().UserId, cancellationToken));

    [HttpPut("{id:int}/active")]
    public async Task<ActionResult<PlatformAccountView>> SetActive(int id, PlatformAccountActiveInput request, CancellationToken cancellationToken) =>
        FromResult(await accounts.SetActiveAsync(id, request, CurrentActor().UserId, cancellationToken));

    [HttpDelete("{id:int}")]
    public async Task<ActionResult<PlatformAccountView>> Delete(int id, CancellationToken cancellationToken) =>
        FromResult(await accounts.DeleteAsync(id, CurrentActor().UserId, cancellationToken));
}
