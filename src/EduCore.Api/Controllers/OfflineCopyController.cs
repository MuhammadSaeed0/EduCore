using EduCore.Api.Platform;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.OfflineCopies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Controllers;

/// <summary>
/// The offline copy sold to customers: its activation codes, the sealed key that signs them and the
/// file customers get (see <see cref="OfflineCopyService"/>). Platform hosts, and accounts with full
/// access only, reads included: a code opens a copy for whoever has it.
/// </summary>
[ApiController]
[PlatformOnly]
[Authorize(Roles = Roles.PlatformSuperAdmin)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("api/platform/offline")]
public sealed class OfflineCopyController(OfflineCopyService offline) : EduCoreControllerBase
{
    /// <summary>The copy with room for the form around it.</summary>
    private const long PackageRequestLimit = OfflinePackageFile.MaxBytes + (64 * 1024);

    private const long ImportRequestLimit = 12 * 1024 * 1024;

    [HttpGet]
    public Task<OfflineOverview> Overview(CancellationToken cancellationToken) => offline.OverviewAsync(cancellationToken);

    [HttpPut("key")]
    public async Task<ActionResult<OfflineOverview>> SetKey(OfflineKeyInput request, CancellationToken cancellationToken) =>
        FromResult(await offline.SetKeyAsync(request, CurrentActor(), cancellationToken));

    [HttpDelete("key")]
    public async Task<ActionResult<OfflineOverview>> RemoveKey(CancellationToken cancellationToken) =>
        FromResult(await offline.RemoveKeyAsync(cancellationToken));

    [HttpGet("codes")]
    public Task<OfflineCodeList> Codes(CancellationToken cancellationToken) => offline.CodesAsync(cancellationToken);

    [HttpPost("codes")]
    public async Task<ActionResult<OfflineCodeView>> AddCode(OfflineCodeInput request, CancellationToken cancellationToken) =>
        FromResult(await offline.AddCodeAsync(request, CurrentActor(), cancellationToken), created: true);

    [HttpPost("codes/import")]
    [RequestSizeLimit(ImportRequestLimit)]
    public async Task<ActionResult<OfflineImportResult>> Import(OfflineLogInput request, CancellationToken cancellationToken) =>
        FromResult(await offline.ImportAsync(request, CurrentActor(), cancellationToken));

    [HttpGet("package")]
    public async Task<ActionResult> Package(CancellationToken cancellationToken) =>
        await offline.PackageAsync(cancellationToken) is { } package
            ? File(package.Data, "application/zip", package.FileName)
            : NotFound();

    [HttpPut("package")]
    [RequestSizeLimit(PackageRequestLimit)]
    public async Task<ActionResult<OfflineOverview>> SetPackage(IFormFile? file, CancellationToken cancellationToken) =>
        FromResult(await offline.SetPackageAsync(await ReadAsync(file, cancellationToken), file?.FileName, CurrentActor(), cancellationToken));

    /// <summary>The uploaded bytes; one past the limit when it is larger, which the service refuses. Null when no file was sent.</summary>
    private static async Task<byte[]?> ReadAsync(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return null;
        }

        if (file.Length > OfflinePackageFile.MaxBytes)
        {
            return new byte[OfflinePackageFile.MaxBytes + 1];
        }

        using var copy = new MemoryStream();
        await file.CopyToAsync(copy, cancellationToken);
        return copy.ToArray();
    }
}
