using EduCore.Api.Branding;
using EduCore.Domain.Branding;
using EduCore.Infrastructure.Branding;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Public identity and look of the centre that owns the requested domain.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/centre")]
public sealed class CentreController(ITenantContext tenant, FeatureService features, BrandingService branding) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CentreInfoResponse>> Get(CancellationToken cancellationToken)
    {
        var t = tenant.Tenant;
        var contact = await branding.ContactAsync(t.CentreId, cancellationToken);
        return new CentreInfoResponse(
            t.Slug,
            t.Name,
            t.Currency,
            t.PrimaryHostName,
            contact.Phone,
            contact.Address,
            await features.EnabledKeysAsync(cancellationToken),
            BrandingHttp.ToResponse(await branding.GetViewAsync(cancellationToken), "/api/centre"));
    }

    [HttpGet("logo")]
    public async Task<ActionResult> Logo(int? v, CancellationToken cancellationToken) =>
        BrandingHttp.Serve(Response, await branding.GetImageAsync(CentreImageKind.Logo, cancellationToken), v);

    [HttpGet("login-image")]
    public async Task<ActionResult> LoginImage(int? v, CancellationToken cancellationToken) =>
        BrandingHttp.Serve(Response, await branding.GetImageAsync(CentreImageKind.LoginImage, cancellationToken), v);
}

/// <param name="Features">Keys of the features that are on, so the client can hide the rest.
/// The server enforces them on every request regardless.</param>
/// <param name="Branding">The centre's colours, layout, pictures and receipt footer.</param>
public sealed record CentreInfoResponse(
    string Slug,
    string Name,
    string Currency,
    string? PrimaryHostName,
    string? Phone,
    string? Address,
    IReadOnlyList<string> Features,
    CentreBrandingResponse Branding);
