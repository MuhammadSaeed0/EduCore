using System.Reflection;
using EduCore.Api.Auth;
using EduCore.Api.Platform;
using EduCore.Infrastructure.Backups;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EduCore.Api.Controllers;

/// <summary>
/// A copy of the centre's own data, for its managers. Always the request's centre (from the host);
/// the file is kept nowhere once downloaded. POST, so the antiforgery check
/// applies and a link on another site cannot start a download.
/// </summary>
[ApiController]
[Authorize(Roles = Roles.Manager)]
[Route("api/export")]
public sealed class CentreExportController(CentreExport export, CentreClock clock) : ControllerBase
{
    [HttpPost]
    [EnableRateLimiting(AuthSetup.ExportRateLimitPolicy)]
    public async Task<IActionResult> Download(CancellationToken cancellationToken)
    {
        var file = TemporaryZip.Create();
        try
        {
            await export.WriteAsync(file, cancellationToken);
            await export.RecordAsync(cancellationToken);
            return TemporaryZip.Send(this, file, export.FileName(clock.Today));
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }
    }
}

/// <summary>
/// A download is built in a temporary file (a ZIP cannot be written to the response as it goes
/// without blocking), which is deleted as soon as the download ends: nothing stays on the server.
/// </summary>
internal static class TemporaryZip
{
    public static FileStream Create() => new(
        Path.Combine(Path.GetTempPath(), $"educore-{Guid.NewGuid():N}.zip"),
        FileMode.CreateNew,
        FileAccess.ReadWrite,
        FileShare.None,
        bufferSize: 81920,
        FileOptions.DeleteOnClose | FileOptions.Asynchronous);

    /// <summary>The result closes the stream when the download ends, which deletes the file.</summary>
    public static FileStreamResult Send(ControllerBase controller, FileStream file, string fileName)
    {
        file.Position = 0;
        controller.Response.Headers.CacheControl = "no-store";
        return controller.File(file, "application/zip", fileName);
    }
}

/// <summary>
/// A backup of the whole database, for the platform's super admins only (operators cannot take
/// one: it holds every centre's data and every account). No backup stays on the server.
/// </summary>
[ApiController]
[PlatformOnly]
[Authorize(Roles = Roles.PlatformAdmin)]
[Route("api/platform/backup")]
public sealed class PlatformBackupController(PlatformBackup backup) : ControllerBase
{
    private static readonly string Version =
        typeof(PlatformBackupController).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";

    /// <summary>When the last backup was taken; any platform admin sees it, so the reminder reaches them.</summary>
    [HttpGet]
    public Task<BackupStatus> Status(CancellationToken cancellationToken) => backup.StatusAsync(cancellationToken);

    [HttpPost]
    [Authorize(Roles = Roles.PlatformSuperAdmin)]
    [EnableRateLimiting(AuthSetup.ExportRateLimitPolicy)]
    public async Task<IActionResult> Download(CancellationToken cancellationToken)
    {
        var file = TemporaryZip.Create();
        try
        {
            await backup.WriteAsync(file, Version, cancellationToken);
            await backup.RecordAsync(cancellationToken);
            return TemporaryZip.Send(this, file, backup.FileName());
        }
        catch
        {
            await file.DisposeAsync();
            throw;
        }
    }
}
