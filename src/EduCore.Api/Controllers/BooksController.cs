using EduCore.Api.Features;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Closing and reopening months: managers only.</summary>
[ApiController]
[Route("api/books")]
[Authorize(Roles = Roles.Manager)]
[RequireFeature(FeatureKeys.Billing)]
public sealed class BooksController(BooksService books) : EduCoreControllerBase
{
    [HttpGet]
    public async Task<ActionResult<BooksView>> Get(CancellationToken cancellationToken) =>
        await books.GetAsync(cancellationToken);

    [HttpPost("{month}/close")]
    public async Task<ActionResult<BooksView>> Close(string month, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await books.CloseAsync(value, CurrentActor(), cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);

    [HttpPost("{month}/reopen")]
    public async Task<ActionResult<BooksView>> Reopen(string month, ReopenInput request, CancellationToken cancellationToken) =>
        TryParseMonth(month, out var value)
            ? FromResult(await books.ReopenAsync(value, request, cancellationToken))
            : Invalid("month", ErrorCodes.OutOfRange);
}
