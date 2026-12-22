using EduCore.Api.Features;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// WhatsApp payment reminders. Staff prepare a reminder for a student who owes money (the
/// server builds the text and records it); managers choose the centre's wording.
/// </summary>
[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Billing)]
public sealed class RemindersController(ReminderService reminders) : EduCoreControllerBase
{
    [HttpPost("students/{id:int}/payment-reminder")]
    public async Task<ActionResult<PaymentReminder>> Prepare(int id, CancellationToken cancellationToken) =>
        FromResult(await reminders.PrepareAsync(id, cancellationToken));

    [HttpGet("reminders/template")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<ReminderTemplateView>> Template(CancellationToken cancellationToken) =>
        await reminders.GetTemplateAsync(cancellationToken);

    [HttpPut("reminders/template")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<ReminderTemplateView>> SetTemplate(ReminderTemplateInput request, CancellationToken cancellationToken) =>
        FromResult(await reminders.SetTemplateAsync(request, cancellationToken));
}
