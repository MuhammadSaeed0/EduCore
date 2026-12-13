using EduCore.Api.Platform;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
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
}
