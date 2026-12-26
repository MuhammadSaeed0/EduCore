using EduCore.Api.Features;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// The last six months of money and attendance, on the managers' home page. A series
/// whose own feature is off is left out of the answer.
/// </summary>
[ApiController]
[Authorize(Roles = Roles.Manager)]
[Route("api/reports/trend")]
[RequireFeature(FeatureKeys.Trend)]
public sealed class TrendController(TrendService trend) : EduCoreControllerBase
{
    [HttpGet]
    public Task<TrendReport> Get(CancellationToken cancellationToken) => trend.GetAsync(cancellationToken);
}
