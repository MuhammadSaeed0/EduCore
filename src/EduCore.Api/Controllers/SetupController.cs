using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Setup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>The first-run setup checklist of the current centre, for its managers.</summary>
[ApiController]
[Authorize(Roles = Roles.Manager)]
[Route("api/setup")]
public sealed class SetupController(SetupService setup) : EduCoreControllerBase
{
    [HttpGet]
    public async Task<ActionResult<SetupState>> Get(CancellationToken cancellationToken) =>
        Ok(await setup.GetAsync(cancellationToken));

    [HttpPost("hide")]
    public async Task<ActionResult<SetupState>> Hide(CancellationToken cancellationToken) =>
        FromResult(await setup.HideAsync(cancellationToken));
}
