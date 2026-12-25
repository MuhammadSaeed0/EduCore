using EduCore.Api.Features;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Messaging;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// WhatsApp payment reminders. Staff prepare a reminder for a student who owes money (the
/// server builds the text and records it), or go through the month's list guardian by guardian;
/// managers choose the centre's wording.
/// </summary>
[ApiController]
[Route("api")]
[Authorize(Roles = Roles.Staff)]
[RequireFeature(FeatureKeys.Billing)]
public sealed class RemindersController(ReminderService reminders, ReminderQueueService queue) : EduCoreControllerBase
{
    /// <summary>The guardians who owe money up to the month, with who was already reminded.</summary>
    [HttpGet("reminders")]
    public async Task<ActionResult<ReminderList>> Queue([FromQuery] string? month, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await queue.ListAsync(value, CurrentActor(), cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);

    /// <summary>The message for a student's guardian, recorded as opened in WhatsApp.</summary>
    [HttpPost("reminders")]
    public async Task<ActionResult<OpenedReminder>> Open([FromQuery] string? month, OpenReminderInput request, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await queue.OpenAsync(value, request, CurrentActor(), cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);

    [HttpDelete("reminders/{id:int}")]
    public async Task<IActionResult> Undo(int id, CancellationToken cancellationToken)
    {
        var result = await queue.UndoAsync(id, CurrentActor(), cancellationToken);
        return result.Succeeded ? NoContent() : FromResult(result).Result!;
    }

    [HttpPost("students/{id:int}/payment-reminder")]
    public async Task<ActionResult<PaymentReminder>> Prepare(int id, CancellationToken cancellationToken) =>
        FromResult(await reminders.PrepareAsync(id, CurrentActor(), cancellationToken));

    [HttpGet("reminders/template")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<ReminderTemplateView>> Template(CancellationToken cancellationToken) =>
        await reminders.GetTemplateAsync(cancellationToken);

    [HttpPut("reminders/template")]
    [Authorize(Roles = Roles.Manager)]
    public async Task<ActionResult<ReminderTemplateView>> SetTemplate(ReminderTemplateInput request, CancellationToken cancellationToken) =>
        FromResult(await reminders.SetTemplateAsync(request, cancellationToken));
}
