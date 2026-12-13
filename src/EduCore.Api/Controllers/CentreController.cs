using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Public identity of the centre that owns the requested domain.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/centre")]
public sealed class CentreController(ITenantContext tenant, FeatureService features) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CentreInfoResponse>> Get(CancellationToken cancellationToken)
    {
        var t = tenant.Tenant;
        return new CentreInfoResponse(t.Slug, t.Name, t.Currency, t.PrimaryHostName, await features.EnabledKeysAsync(cancellationToken));
    }
}

/// <param name="Features">Keys of the features that are on, so the client can hide the rest.
/// The server enforces them on every request regardless.</param>
public sealed record CentreInfoResponse(string Slug, string Name, string Currency, string? PrimaryHostName, IReadOnlyList<string> Features);
