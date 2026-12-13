using EduCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Liveness and database connectivity check. Returns no tenant data.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/health")]
public sealed class HealthController(EduCoreDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken)
    {
        var database = await db.Database.CanConnectAsync(cancellationToken);
        var body = new { status = database ? "ok" : "degraded", database };
        return database ? Ok(body) : StatusCode(StatusCodes.Status503ServiceUnavailable, body);
    }
}
