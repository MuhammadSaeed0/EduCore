using System.Globalization;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Students;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// Adding students from a CSV file saved from Excel: the template, a preview of every row, then the
/// import of the rows the manager chose. Managers only.
/// </summary>
[ApiController]
[Route("api/students/import")]
[Authorize(Roles = Roles.Manager)]
public sealed class StudentImportController(StudentImportService import) : EduCoreControllerBase
{
    /// <summary>Uploads larger than this are refused before they are read.</summary>
    private const long RequestLimit = StudentImportService.MaxBytes + (64 * 1024);

    [HttpGet("template")]
    public ActionResult Template()
    {
        Response.Headers.CacheControl = "no-store";
        return File(StudentImportService.Template(), "text/csv; charset=utf-8", "students-template.csv");
    }

    [HttpPost("preview")]
    [RequestSizeLimit(RequestLimit)]
    public async Task<ActionResult<StudentImportPreview>> Preview(IFormFile? file, CancellationToken cancellationToken) =>
        FromResult(await import.PreviewAsync(await ReadAsync(file, cancellationToken), cancellationToken));

    /// <param name="rows">The chosen rows' numbers, separated by commas.</param>
    [HttpPost]
    [RequestSizeLimit(RequestLimit)]
    public async Task<ActionResult<StudentImportDone>> Import(
        IFormFile? file,
        [FromForm] string? token,
        [FromForm] string? rows,
        CancellationToken cancellationToken)
    {
        var numbers = new List<int>();
        foreach (var part in (rows ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                return Invalid("rows", ErrorCodes.OutOfRange);
            }

            numbers.Add(number);
        }

        return FromResult(await import.ImportAsync(await ReadAsync(file, cancellationToken), file?.FileName, token, numbers, cancellationToken));
    }

    /// <summary>The upload in memory, at most one byte past the limit (the service refuses it as too large).</summary>
    private static async Task<byte[]?> ReadAsync(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return null;
        }

        if (file.Length > StudentImportService.MaxBytes)
        {
            return new byte[StudentImportService.MaxBytes + 1];
        }

        await using var source = file.OpenReadStream();
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            copy.Write(buffer, 0, read);
            if (copy.Length > StudentImportService.MaxBytes)
            {
                break;
            }
        }

        return copy.ToArray();
    }
}
