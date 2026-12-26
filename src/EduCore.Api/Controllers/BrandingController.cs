using EduCore.Api.Branding;
using EduCore.Domain.Branding;
using EduCore.Infrastructure.Branding;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>The centre's look (colour, layout, pictures, receipt footer). Managers only.</summary>
[ApiController]
[Authorize(Roles = Roles.Manager)]
[Route("api/branding")]
public sealed class BrandingController(BrandingService branding) : EduCoreControllerBase
{
    [HttpGet]
    public async Task<BrandingSettings> Get(CancellationToken cancellationToken) =>
        await branding.GetSettingsAsync(cancellationToken);

    [HttpPut]
    public async Task<ActionResult<BrandingSettings>> Update(BrandingInput request, CancellationToken cancellationToken) =>
        FromResult(await branding.UpdateAsync(request, cancellationToken: cancellationToken));

    [HttpPut("logo")]
    [RequestSizeLimit(BrandingHttp.RequestLimit)]
    public async Task<ActionResult<BrandingSettings>> SetLogo(IFormFile? file, CancellationToken cancellationToken) =>
        FromResult(await branding.SetImageAsync(CentreImageKind.Logo, await BrandingHttp.ReadAsync(file, CentreImageKind.Logo, cancellationToken), cancellationToken));

    [HttpDelete("logo")]
    public async Task<ActionResult<BrandingSettings>> RemoveLogo(CancellationToken cancellationToken) =>
        FromResult(await branding.RemoveImageAsync(CentreImageKind.Logo, cancellationToken));

    /// <summary>The icons of the installed app, drawn from the logo of version <paramref name="v"/>.</summary>
    [HttpPut("app-icons")]
    [RequestSizeLimit(BrandingHttp.RequestLimit)]
    public async Task<ActionResult<BrandingSettings>> SetAppIcons(int v, IFormFile? icon180, IFormFile? icon192, IFormFile? icon512, CancellationToken cancellationToken)
    {
        var icons = await BrandingHttp.ReadAppIconsAsync(icon180, icon192, icon512, cancellationToken);
        return FromResult(await branding.SetAppIconsAsync(v, icons, cancellationToken));
    }

    [HttpPut("login-image")]
    [RequestSizeLimit(BrandingHttp.RequestLimit)]
    public async Task<ActionResult<BrandingSettings>> SetLoginImage(IFormFile? file, CancellationToken cancellationToken) =>
        FromResult(await branding.SetImageAsync(CentreImageKind.LoginImage, await BrandingHttp.ReadAsync(file, CentreImageKind.LoginImage, cancellationToken), cancellationToken));

    [HttpDelete("login-image")]
    public async Task<ActionResult<BrandingSettings>> RemoveLoginImage(CancellationToken cancellationToken) =>
        FromResult(await branding.RemoveImageAsync(CentreImageKind.LoginImage, cancellationToken));
}
