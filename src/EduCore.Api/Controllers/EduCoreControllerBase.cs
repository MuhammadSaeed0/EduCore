using EduCore.Infrastructure.Common;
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
            ResultStatus.Conflict => Errors(StatusCodes.Status409Conflict, "The request conflicts with existing data.", result.Errors),
            _ => Errors(StatusCodes.Status400BadRequest, "One or more values are invalid.", result.Errors),
        };
    }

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
