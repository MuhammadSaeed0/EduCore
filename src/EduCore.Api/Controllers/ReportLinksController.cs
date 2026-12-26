using EduCore.Api.Auth;
using EduCore.Api.Features;
using EduCore.Api.Reports;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EduCore.Api.Controllers;

/// <summary>
/// Links that open a student's monthly report without signing in. Staff make one to send to the
/// guardian; managers see the student's links and stop them; whoever holds one reads the report.
/// </summary>
[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Staff)]
public sealed class ReportLinksController(ReportLinkService links, CentreClock clock) : EduCoreControllerBase
{
    /// <summary>A new link for the month (yyyy-MM), in a WhatsApp message to the guardian. The link is answered once.</summary>
    [HttpPost("students/{id:int}/report-links")]
    [RequireFeature(FeatureKeys.ReportLink)]
    public async Task<ActionResult<ReportLinkMessage>> Create(int id, [FromQuery] string? month, CancellationToken cancellationToken)
    {
        if (!TryParseMonth(month, out var value) || value < Months.Earliest || value > Months.Start(clock.Today))
        {
            return Invalid("month", ErrorCodes.OutOfRange);
        }

        // The host was matched to this centre's own domains before the request got here.
        Response.Headers.CacheControl = "no-store";
        return FromResult(await links.CreateAsync(id, value, $"{Request.Scheme}://{Request.Host}", CurrentActor(), cancellationToken));
    }

    /// <summary>The student's links that still open.</summary>
    [HttpGet("students/{id:int}/report-links")]
    [RequireFeature(FeatureKeys.ReportLink)]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<IReadOnlyList<ReportLinkView>>> List(int id, CancellationToken cancellationToken) =>
        FromResult(await links.ListAsync(id, cancellationToken));

    [HttpDelete("students/{id:int}/report-links/{linkId:int}")]
    [RequireFeature(FeatureKeys.ReportLink)]
    [Authorize(Roles = Roles.Manager)]
    public async Task<IActionResult> Revoke(int id, int linkId, CancellationToken cancellationToken)
    {
        var result = await links.RevokeAsync(id, linkId, cancellationToken);
        return result.Succeeded ? NoContent() : FromResult(result).Result!;
    }

    /// <summary>The report behind a link. Unknown, ended, stopped and other centres' links all answer 404.</summary>
    [HttpGet("shared-reports/{token}")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthSetup.SharedReportRateLimitPolicy)]
    public async Task<ActionResult<SharedReport>> Read(string token, CancellationToken cancellationToken)
    {
        SharedReportPage.KeepPrivate(Response);
        return await links.ReadAsync(token, cancellationToken) is { } report ? report : NotFound();
    }
}
