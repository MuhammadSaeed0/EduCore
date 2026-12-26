using EduCore.Api.Branding;
using EduCore.Api.Platform;
using EduCore.Domain.Branding;
using EduCore.Infrastructure.Branding;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Platform administration of centres. Platform hosts and platform administrators only.</summary>
[ApiController]
[PlatformOnly]
[Authorize(Roles = Roles.PlatformAdmin)]
[Route("api/platform")]
public sealed class PlatformController(PlatformCentreService centres, AuditLog audit) : EduCoreControllerBase
{
    [HttpGet("plans")]
    public async Task<IReadOnlyList<PlanView>> Plans(CancellationToken cancellationToken) =>
        await centres.PlansAsync(cancellationToken);

    [HttpGet("centres")]
    public async Task<IReadOnlyList<CentreSummary>> List(CancellationToken cancellationToken) =>
        await centres.ListAsync(cancellationToken);

    [HttpGet("centres/{id:int}")]
    public async Task<ActionResult<CentreDetail>> Get(int id, CancellationToken cancellationToken) =>
        FromResult(await centres.GetAsync(id, cancellationToken));

    [HttpPost("centres")]
    public async Task<ActionResult<CentreDetail>> Create(NewCentreInput request, CancellationToken cancellationToken) =>
        FromResult(await centres.CreateAsync(request, cancellationToken), created: true);

    [HttpGet("centres/{id:int}/audit")]
    public async Task<ActionResult<PagedResult<AuditItem>>> Audit(int id, string? area, int page = 1, CancellationToken cancellationToken = default) =>
        area is not null && !AuditActions.Areas.Contains(area) ? Invalid("area", ErrorCodes.OutOfRange)
        : await centres.ExistsAsync(id, cancellationToken) ? await audit.ListForAsync(id, area, page, cancellationToken)
        : NotFound();

    // ---- Features: the same switch the centre's managers use, run for the given centre ----

    [HttpGet("centres/{id:int}/features")]
    public async Task<ActionResult<CentreFeatures>> Features(int id, CancellationToken cancellationToken) =>
        FromResult(await centres.InCentreAsync(id, services =>
            services.GetRequiredService<FeatureService>().ListAsync(cancellationToken), cancellationToken));

    [HttpPut("centres/{id:int}/features/{key}")]
    public async Task<ActionResult<FeatureState>> SetFeature(int id, string key, FeatureToggle request, CancellationToken cancellationToken)
    {
        var actor = CurrentActor();
        return FromResult(await centres.InCentreAsync(id, services =>
            services.GetRequiredService<FeatureService>().SetAsync(key, request, actor, byPlatform: true, cancellationToken), cancellationToken));
    }

    // ---- Limits: only the platform sets them; the count runs in the centre's scope ----

    [HttpGet("centres/{id:int}/limits")]
    public async Task<ActionResult<IReadOnlyList<LimitState>>> Limits(int id, CancellationToken cancellationToken) =>
        FromResult(await centres.InCentreAsync(id, async services =>
            Result<IReadOnlyList<LimitState>>.Ok(await services.GetRequiredService<LimitService>().ListAsync(cancellationToken)), cancellationToken));

    [HttpPut("centres/{id:int}/limits")]
    public async Task<ActionResult<IReadOnlyList<LimitState>>> SetLimits(int id, LimitsInput request, CancellationToken cancellationToken)
    {
        var actor = CurrentActor();
        return FromResult(await centres.InCentreAsync(id, services =>
            services.GetRequiredService<LimitService>().SetAsync(request, actor.UserId, cancellationToken), cancellationToken));
    }

    // ---- Branding: the same service the centre's managers use, run for the given centre ----

    [HttpGet("centres/{id:int}/branding")]
    public async Task<ActionResult<BrandingSettings>> Branding(int id, CancellationToken cancellationToken) =>
        FromResult(await centres.InCentreAsync(id, async services =>
            Result<BrandingSettings>.Ok(await services.GetRequiredService<BrandingService>().GetSettingsAsync(cancellationToken)), cancellationToken));

    [HttpPut("centres/{id:int}/branding")]
    public async Task<ActionResult<BrandingSettings>> UpdateBranding(int id, BrandingInput request, CancellationToken cancellationToken) =>
        FromResult(await centres.InCentreAsync(id, services =>
            services.GetRequiredService<BrandingService>().UpdateAsync(request, byPlatform: true, cancellationToken), cancellationToken));

    [HttpPut("centres/{id:int}/branding/{image}")]
    [RequestSizeLimit(BrandingHttp.RequestLimit)]
    public async Task<ActionResult<BrandingSettings>> SetImage(int id, string image, IFormFile? file, CancellationToken cancellationToken)
    {
        if (ImageKind(image) is not { } kind)
        {
            return NotFound();
        }

        var data = await BrandingHttp.ReadAsync(file, kind, cancellationToken);
        return FromResult(await centres.InCentreAsync(id, services =>
            services.GetRequiredService<BrandingService>().SetImageAsync(kind, data, cancellationToken), cancellationToken));
    }

    /// <summary>The icons of the installed app, drawn from the logo of version <paramref name="v"/>.</summary>
    [HttpPut("centres/{id:int}/branding/app-icons")]
    [RequestSizeLimit(BrandingHttp.RequestLimit)]
    public async Task<ActionResult<BrandingSettings>> SetAppIcons(int id, int v, IFormFile? icon180, IFormFile? icon192, IFormFile? icon512, CancellationToken cancellationToken)
    {
        var icons = await BrandingHttp.ReadAppIconsAsync(icon180, icon192, icon512, cancellationToken);
        return FromResult(await centres.InCentreAsync(id, services =>
            services.GetRequiredService<BrandingService>().SetAppIconsAsync(v, icons, cancellationToken), cancellationToken));
    }

    [HttpDelete("centres/{id:int}/branding/{image}")]
    public async Task<ActionResult<BrandingSettings>> RemoveImage(int id, string image, CancellationToken cancellationToken) =>
        ImageKind(image) is { } kind
            ? FromResult(await centres.InCentreAsync(id, services =>
                services.GetRequiredService<BrandingService>().RemoveImageAsync(kind, cancellationToken), cancellationToken))
            : NotFound();

    [HttpGet("centres/{id:int}/branding/{image}")]
    public async Task<ActionResult> Image(int id, string image, int? v, CancellationToken cancellationToken)
    {
        if (ImageKind(image) is not { } kind)
        {
            return NotFound();
        }

        var stored = await centres.InCentreAsync(id, async services =>
            Result<StoredImage?>.Ok(await services.GetRequiredService<BrandingService>().GetImageAsync(kind, cancellationToken)), cancellationToken);
        return BrandingHttp.Serve(Response, stored.Value, v);
    }

    private static CentreImageKind? ImageKind(string image) => BrandingHttp.ImageKind(image);

    [HttpPut("centres/{id:int}")]
    public async Task<ActionResult<CentreDetail>> Update(int id, CentreInput request, CancellationToken cancellationToken) =>
        FromResult(await centres.UpdateAsync(id, request, cancellationToken));

    [HttpPut("centres/{id:int}/status")]
    public async Task<ActionResult<CentreDetail>> SetStatus(int id, CentreStatusInput request, CancellationToken cancellationToken) =>
        FromResult(await centres.SetStatusAsync(id, request, cancellationToken));

    [HttpPut("centres/{id:int}/plan")]
    public async Task<ActionResult<CentreDetail>> SetPlan(int id, CentrePlanInput request, CancellationToken cancellationToken) =>
        FromResult(await centres.SetPlanAsync(id, request, cancellationToken));

    [HttpPost("centres/{id:int}/domains")]
    public async Task<ActionResult<CentreDetail>> AddDomain(int id, DomainInput request, CancellationToken cancellationToken) =>
        FromResult(await centres.AddDomainAsync(id, request, cancellationToken));

    [HttpDelete("centres/{id:int}/domains/{domainId:int}")]
    public async Task<ActionResult<CentreDetail>> RemoveDomain(int id, int domainId, CancellationToken cancellationToken) =>
        FromResult(await centres.RemoveDomainAsync(id, domainId, cancellationToken));

    [HttpPut("centres/{id:int}/domains/{domainId:int}/primary")]
    public async Task<ActionResult<CentreDetail>> SetPrimaryDomain(int id, int domainId, CancellationToken cancellationToken) =>
        FromResult(await centres.SetPrimaryDomainAsync(id, domainId, cancellationToken));

    [HttpPost("centres/{id:int}/managers")]
    public async Task<ActionResult<ManagerView>> AddManager(int id, NewManagerInput request, CancellationToken cancellationToken) =>
        FromResult(await centres.AddManagerAsync(id, request, cancellationToken), created: true);

    [HttpPut("centres/{id:int}/managers/{userId:int}")]
    public Task<ActionResult<CentreDetail>> UpdateManager(int id, int userId, ManagerInput request, CancellationToken cancellationToken) =>
        ChangeManagerAsync(id, managers => managers.UpdateAsync(userId, request, cancellationToken), cancellationToken);

    /// <summary>The only time the temporary password is shown.</summary>
    [HttpPost("centres/{id:int}/managers/{userId:int}/password")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<TemporaryPassword>> ResetManagerPassword(int id, int userId, CancellationToken cancellationToken) =>
        FromResult(await centres.InCentreAsync(id, services =>
            services.GetRequiredService<CentreManagerService>().ResetPasswordAsync(userId, cancellationToken), cancellationToken));

    [HttpPut("centres/{id:int}/managers/{userId:int}/active")]
    public Task<ActionResult<CentreDetail>> SetManagerActive(int id, int userId, ManagerActiveInput request, CancellationToken cancellationToken) =>
        ChangeManagerAsync(id, managers => managers.SetActiveAsync(userId, request, cancellationToken), cancellationToken);

    [HttpPut("centres/{id:int}/managers/{userId:int}/owner")]
    public Task<ActionResult<CentreDetail>> SetManagerOwner(int id, int userId, CancellationToken cancellationToken) =>
        ChangeManagerAsync(id, managers => managers.SetOwnerAsync(userId, cancellationToken), cancellationToken);

    [HttpDelete("centres/{id:int}/managers/{userId:int}")]
    public Task<ActionResult<CentreDetail>> DeleteManager(int id, int userId, CancellationToken cancellationToken) =>
        ChangeManagerAsync(id, managers => managers.DeleteAsync(userId, cancellationToken), cancellationToken);

    /// <summary>Changes a manager in the centre's scope and answers with the centre as it is now.</summary>
    private async Task<ActionResult<CentreDetail>> ChangeManagerAsync(
        int id, Func<CentreManagerService, Task<Result<bool>>> change, CancellationToken cancellationToken)
    {
        var result = await centres.InCentreAsync(id, services =>
            change(services.GetRequiredService<CentreManagerService>()), cancellationToken);
        return FromResult(result.Succeeded ? await centres.GetAsync(id, cancellationToken) : result.As<CentreDetail>());
    }
}
