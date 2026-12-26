using EduCore.Api.Features;
using EduCore.Infrastructure.Alerts;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// The bell in the top bar. An alert of another feature that is off is left out.
/// </summary>
[ApiController]
[Authorize(Roles = Roles.Staff)]
[Route("api/alerts")]
[RequireFeature(FeatureKeys.Alerts)]
public sealed class AlertsController(AlertService alerts) : EduCoreControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<AlertView>> List(CancellationToken cancellationToken) =>
        alerts.ListAsync(CurrentActor().UserId, User.IsInRole(Roles.Manager), cancellationToken);

    /// <summary>Hides an alert for the signed-in person until something new is in it.</summary>
    [HttpPost("{kind}/dismiss")]
    public Task<IReadOnlyList<AlertView>> Dismiss(string kind, AlertDismissInput input, CancellationToken cancellationToken) =>
        alerts.DismissAsync(kind, input, CurrentActor().UserId, User.IsInRole(Roles.Manager), cancellationToken);

    [HttpGet("settings")]
    [Authorize(Roles = Roles.Manager)]
    public Task<AlertSettings> Settings(CancellationToken cancellationToken) => alerts.SettingsAsync(cancellationToken);

    [HttpPut("settings")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<AlertSettings>> SetSettings(AlertSettings input, CancellationToken cancellationToken) =>
        FromResult(await alerts.SetSettingsAsync(input, cancellationToken));
}
