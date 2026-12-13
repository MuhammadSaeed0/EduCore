using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Public identity of the centre that owns the requested domain.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/centre")]
public sealed class CentreController(ITenantContext tenant) : ControllerBase
{
    [HttpGet]
    public ActionResult<CentreInfoResponse> Get()
    {
        var t = tenant.Tenant;
        return new CentreInfoResponse(t.Slug, t.Name, t.Currency, t.PrimaryHostName);
    }
}

public sealed record CentreInfoResponse(string Slug, string Name, string Currency, string? PrimaryHostName);
