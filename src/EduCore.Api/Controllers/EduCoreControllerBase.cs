using System.Globalization;
using System.Security.Claims;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Exports;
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

    /// <summary>An optional month (yyyy-MM) filter; the error to answer when it does not parse.</summary>
    protected ActionResult? ReadOptionalMonth(string? text, out DateOnly? month)
    {
        month = null;
        if (text is null)
        {
            return null;
        }

        if (!TryParseMonth(text, out var value))
        {
            return Invalid("month", ErrorCodes.OutOfRange);
        }

        month = value;
        return null;
    }

    /// <summary>Optional from and to dates (yyyy-MM-dd); the error to answer for the first that does not parse.</summary>
    protected ActionResult? ReadPeriod(string? from, string? to, out DateOnly? start, out DateOnly? end)
    {
        start = end = null;
        if (from is not null)
        {
            if (!TryParseDate(from, out var value))
            {
                return Invalid("from", ErrorCodes.OutOfRange);
            }

            start = value;
        }

        if (to is not null)
        {
            if (!TryParseDate(to, out var value))
            {
                return Invalid("to", ErrorCodes.OutOfRange);
            }

            end = value;
        }

        return null;
    }

    /// <summary>The list matched more rows than one export may hold (<see cref="ExportLimits.MaxRows"/>).</summary>
    protected ActionResult TooManyRows() => Invalid("rows", ErrorCodes.TooMany);

    /// <summary>Records the export in the centre's audit trail, then sends the sheet as a CSV download.</summary>
    protected async Task<ActionResult> CsvAsync(ListExport export, string list, object filters, CsvSheet sheet, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(export);
        ArgumentNullException.ThrowIfNull(sheet);
        await export.RecordAsync(list, filters, sheet.Rows, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return File(sheet.ToBytes(), "text/csv; charset=utf-8", export.FileName(list));
    }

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
