using EduCore.Api.Platform;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// What the platform bills each centre: subscription periods and payments. Platform hosts and
/// platform administrators only; a centre never reads it.
/// </summary>
[ApiController]
[PlatformOnly]
[Authorize(Roles = Roles.PlatformAdmin)]
[Route("api/platform")]
public sealed class PlatformBillingController(PlatformBillingService billing) : EduCoreControllerBase
{
    [HttpGet("billing")]
    public Task<BillingOverview> Overview(CancellationToken cancellationToken) => billing.OverviewAsync(cancellationToken);

    [HttpGet("centres/{id:int}/billing")]
    public async Task<ActionResult<CentreBilling>> Centre(int id, CancellationToken cancellationToken) =>
        FromResult(await billing.ForCentreAsync(id, cancellationToken));

    [HttpPost("centres/{id:int}/billing/periods")]
    public async Task<ActionResult<CentreBilling>> AddPeriod(int id, SubscriptionInput request, CancellationToken cancellationToken) =>
        FromResult(await billing.AddPeriodAsync(id, request, cancellationToken), created: true);

    [HttpPut("centres/{id:int}/billing/periods/{periodId:int}")]
    public async Task<ActionResult<CentreBilling>> UpdatePeriod(int id, int periodId, SubscriptionInput request, CancellationToken cancellationToken) =>
        FromResult(await billing.UpdatePeriodAsync(id, periodId, request, cancellationToken));

    [HttpDelete("centres/{id:int}/billing/periods/{periodId:int}")]
    public async Task<ActionResult<CentreBilling>> RemovePeriod(int id, int periodId, CancellationToken cancellationToken) =>
        FromResult(await billing.RemovePeriodAsync(id, periodId, cancellationToken));

    [HttpPost("centres/{id:int}/billing/payments")]
    public async Task<ActionResult<CentreBilling>> AddPayment(int id, CentrePaymentInput request, CancellationToken cancellationToken) =>
        FromResult(await billing.AddPaymentAsync(id, request, CurrentActor(), cancellationToken), created: true);

    /// <summary>The payment's receipt, to print for the centre.</summary>
    [HttpGet("centres/{id:int}/billing/payments/{paymentId:int}")]
    public async Task<ActionResult<CentreReceipt>> Receipt(int id, int paymentId, CancellationToken cancellationToken) =>
        FromResult(await billing.ReceiptAsync(id, paymentId, cancellationToken));

    [HttpDelete("centres/{id:int}/billing/payments/{paymentId:int}")]
    public async Task<ActionResult<CentreBilling>> RemovePayment(int id, int paymentId, CancellationToken cancellationToken) =>
        FromResult(await billing.RemovePaymentAsync(id, paymentId, cancellationToken));

    /// <summary>The renewal reminder for the centre's manager, recorded as opened in WhatsApp.</summary>
    [HttpPost("centres/{id:int}/billing/reminder")]
    public async Task<ActionResult<RenewalReminder>> Remind(int id, CancellationToken cancellationToken) =>
        FromResult(await billing.RemindAsync(id, cancellationToken));

    // ---- What receipts and reminders say: platform super admins, like the platform's other settings ----

    [HttpGet("billing/settings")]
    [Authorize(Roles = Roles.PlatformSuperAdmin)]
    public Task<BillingSettingsView> Settings(CancellationToken cancellationToken) => billing.SettingsAsync(cancellationToken);

    [HttpPut("billing/settings")]
    [Authorize(Roles = Roles.PlatformSuperAdmin)]
    public async Task<ActionResult<BillingSettingsView>> SetSettings(BillingSettingsInput request, CancellationToken cancellationToken) =>
        FromResult(await billing.SetSettingsAsync(request, cancellationToken));
}
