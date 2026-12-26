using EduCore.Api.Branding;
using EduCore.Api.Platform;
using EduCore.Infrastructure.Branding;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// The platform administration site's own look, stored apart from every centre's. Only a platform
/// super admin changes it; the site reads it (signed in or not) to style itself.
/// </summary>
[ApiController]
[PlatformOnly]
[Route("api/platform/branding")]
public sealed class PlatformBrandingController([FromKeyedServices(BrandingKeys.Platform)] BrandingService branding) : EduCoreControllerBase
{
    private const string ImageBase = "/api/platform/branding";

    /// <summary>What the site applies, for everyone on the platform host (the sign-in page too).</summary>
    [HttpGet("view")]
    [AllowAnonymous]
    public async Task<CentreBrandingResponse> View(CancellationToken cancellationToken) =>
        BrandingHttp.ToResponse(await branding.GetViewAsync(cancellationToken), ImageBase);

    [HttpGet("{image:regex(^(logo|login-image)$)}")]
    [AllowAnonymous]
    public async Task<ActionResult> Image(string image, int? v, CancellationToken cancellationToken) =>
        BrandingHttp.ImageKind(image) is { } kind
            ? BrandingHttp.Serve(Response, await branding.GetImageAsync(kind, cancellationToken), v)
            : NotFound();

    [HttpGet]
    [Authorize(Roles = Roles.PlatformSuperAdmin)]
    public async Task<BrandingSettings> Get(CancellationToken cancellationToken) =>
        await branding.GetSettingsAsync(cancellationToken);

    [HttpPut]
    [Authorize(Roles = Roles.PlatformSuperAdmin)]
    public async Task<ActionResult<BrandingSettings>> Update(BrandingInput request, CancellationToken cancellationToken) =>
        FromResult(await branding.UpdateAsync(request, byPlatform: true, cancellationToken));

    [HttpPut("{image}")]
    [Authorize(Roles = Roles.PlatformSuperAdmin)]
    [RequestSizeLimit(BrandingHttp.RequestLimit)]
    public async Task<ActionResult<BrandingSettings>> SetImage(string image, IFormFile? file, CancellationToken cancellationToken)
    {
        if (BrandingHttp.ImageKind(image) is not { } kind)
        {
            return NotFound();
        }

        var data = await BrandingHttp.ReadAsync(file, kind, cancellationToken);
        return FromResult(await branding.SetImageAsync(kind, data, cancellationToken));
    }

    /// <summary>The icons of the installed app, drawn from the logo of version <paramref name="v"/>.</summary>
    [HttpPut("app-icons")]
    [Authorize(Roles = Roles.PlatformSuperAdmin)]
    [RequestSizeLimit(BrandingHttp.RequestLimit)]
    public async Task<ActionResult<BrandingSettings>> SetAppIcons(int v, IFormFile? icon180, IFormFile? icon192, IFormFile? icon512, CancellationToken cancellationToken)
    {
        var icons = await BrandingHttp.ReadAppIconsAsync(icon180, icon192, icon512, cancellationToken);
        return FromResult(await branding.SetAppIconsAsync(v, icons, cancellationToken));
    }

    [HttpDelete("{image}")]
    [Authorize(Roles = Roles.PlatformSuperAdmin)]
    public async Task<ActionResult<BrandingSettings>> RemoveImage(string image, CancellationToken cancellationToken) =>
        BrandingHttp.ImageKind(image) is { } kind
            ? FromResult(await branding.RemoveImageAsync(kind, cancellationToken))
            : NotFound();
}
