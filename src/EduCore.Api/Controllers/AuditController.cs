using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>The centre's audit trail. Managers only; always the request's own centre.</summary>
[ApiController]
[Authorize(Roles = Roles.Manager)]
[Route("api/audit")]
public sealed class AuditController(AuditLog audit) : EduCoreControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<AuditItem>>> List(string? area, int page = 1, CancellationToken cancellationToken = default) =>
        area is not null && !AuditActions.Areas.Contains(area)
            ? Invalid("area", ErrorCodes.OutOfRange)
            : await audit.ListAsync(area, page, cancellationToken);
}
