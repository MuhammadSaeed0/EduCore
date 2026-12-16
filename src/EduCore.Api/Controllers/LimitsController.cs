using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Limits;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// The centre's own limits and usage, read-only. There is no write endpoint on centre hosts:
/// limits are set only through the platform API, which centre hosts do not serve.
/// </summary>
[ApiController]
[Authorize(Roles = Roles.Manager)]
[Route("api/limits")]
public sealed class LimitsController(LimitService limits) : EduCoreControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<LimitState>>> List(CancellationToken cancellationToken) =>
        Ok(await limits.ListAsync(cancellationToken));
}
