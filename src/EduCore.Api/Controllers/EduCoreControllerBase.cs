using System.Globalization;
using System.Security.Claims;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>Maps service results to HTTP answers in one consistent shape.</summary>
public abstract class EduCoreControllerBase : ControllerBase
{
    protected ActionResult<T> FromResult<T>(Result<T> result, bool created = false)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Status switch
        {
            ResultStatus.Ok => created ? StatusCode(StatusCodes.Status201Created, result.Value) : Ok(result.Value),
            ResultStatus.NotFound => Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not found.",
                extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.NotFound }),
            ResultStatus.Conflict when result.Message is not null => Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "A limit set for the centre was reached.",
                extensions: new Dictionary<string, object?> { ["code"] = ErrorCodes.LimitReached, ["message"] = result.Message }),
            ResultStatus.Conflict => Errors(StatusCodes.Status409Conflict, "The request conflicts with existing data.", result.Errors),
            _ => Errors(StatusCodes.Status400BadRequest, "One or more values are invalid.", result.Errors),
        };
    }

    /// <summary>The signed-in user, from the authentication cookie (never from the request body).</summary>
    protected Actor CurrentActor() => new(
        int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!, CultureInfo.InvariantCulture),
        User.FindFirstValue(EduCoreClaims.FullName) ?? "");

    /// <summary>"2026-12" → 2026-12-01.</summary>
    protected static bool TryParseMonth(string? text, out DateOnly month) =>
        DateOnly.TryParseExact(text + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out month);

    /// <summary>"2026-12-13" → the date.</summary>
    protected static bool TryParseDate(string? text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);

    protected ActionResult Invalid(string field, string code) => Errors(
        StatusCodes.Status400BadRequest,
        "One or more values are invalid.",
        new Dictionary<string, string[]> { [field] = [code] });

    private ObjectResult Errors(int status, string title, IReadOnlyDictionary<string, string[]> errors)
    {
        var details = new ValidationProblemDetails(errors.ToDictionary(e => e.Key, e => e.Value))
        {
            Status = status,
            Title = title,
            Instance = HttpContext.Request.Path,
        };
        return new ObjectResult(details) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }
}
