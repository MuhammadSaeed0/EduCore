using EduCore.Api.Auth;
using EduCore.Api.Features;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Exports;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static EduCore.Infrastructure.Exports.CsvSheet;

namespace EduCore.Api.Controllers;

/// <summary>
/// The centre's audit trail. Managers, and employees given the audit log permission; always the request's own centre. Switching the
/// audit_log feature off hides the trail from the centre; entries are still recorded and the
/// platform admin still sees them.
/// </summary>
[ApiController]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.AuditLog)]
[RequirePermission(StaffRights.AuditLog)]
[Route("api/audit")]
public sealed class AuditController(AuditLog audit) : EduCoreControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<AuditItem>>> List(string? area, int page = 1, CancellationToken cancellationToken = default) =>
        area is not null && !AuditActions.Areas.Contains(area)
            ? Invalid("area", ErrorCodes.OutOfRange)
            : await audit.ListAsync(area, page, cancellationToken);

    /// <summary>The whole trail for the area filter, newest first, as a CSV file for Excel.</summary>
    [HttpPost("export")]
    [EnableRateLimiting(AuthSetup.ListExportRateLimitPolicy)]
    public async Task<ActionResult> Export([FromQuery] string? area, [FromServices] ListExport export, CancellationToken cancellationToken = default)
    {
        if (area is not null && !AuditActions.Areas.Contains(area))
        {
            return Invalid("area", ErrorCodes.OutOfRange);
        }

        var list = await audit.ListAllAsync(area, cancellationToken);
        if (list.Total > ExportLimits.MaxRows)
        {
            return TooManyRows();
        }

        var sheet = new CsvSheet("التاريخ والوقت", "بواسطة", "من إدارة المنصة", "العملية", "الرقم", "التفاصيل");
        foreach (var e in list.Items)
        {
            sheet.Add(
                DateTime(e.CreatedAtUtc), Text(e.ActorName), YesNo(e.ByPlatform), Text(ExportNames.Action(e.Action)), Text(e.EntityRef),
                Text(ExportNames.Details(e.Details)));
        }

        return await CsvAsync(export, ExportLists.Audit, new { area }, sheet, cancellationToken);
    }
}
