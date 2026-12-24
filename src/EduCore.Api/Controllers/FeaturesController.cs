using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>The centre's plan and features (teachers read them too, for their menu). Managers switch features of their plan on or off.</summary>
[ApiController]
[Authorize(Roles = Roles.StaffOrTeacher)]
[Route("api/features")]
public sealed class FeaturesController(FeatureService features) : EduCoreControllerBase
{
    [HttpGet]
    public async Task<ActionResult<CentreFeatures>> List(CancellationToken cancellationToken) =>
        FromResult(await features.ListAsync(cancellationToken));

    [HttpPut("{key}")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<FeatureState>> Set(string key, FeatureToggle request, CancellationToken cancellationToken) =>
        FromResult(await features.SetAsync(key, request, CurrentActor(), cancellationToken: cancellationToken));
}
