using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EduCore.Domain.OfflineCopies;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.OfflineCopies;

/// <summary>The seller's private key as the browser sealed it; only the passphrase opens it.</summary>
public sealed record OfflineKeyView(int Iterations, byte[] Salt, byte[] Iv, byte[] Cipher, DateTime UpdatedAtUtc, string UpdatedBy);

public sealed record OfflinePackageView(string FileName, int Size, string Sha256, DateTime UploadedAtUtc, string UploadedBy);

/// <summary>What the page starts from. Null key: codes cannot be made here yet; null package: no file uploaded.</summary>
public sealed record OfflineOverview(OfflinePublicKey PublicKey, OfflineKeyView? Key, OfflinePackageView? Package);

/// <param name="Proof">
/// The seller's key's signature over <c>EK1.iterations.salt.iv.cipher</c> (the last three base64url): it shows
/// that the sender holds the key customers' copies trust, without sending it.
/// </param>
public sealed record OfflineKeyInput(int? Iterations, byte[]? Salt, byte[]? Iv, byte[]? Cipher, byte[]? Proof);

public sealed record OfflineCodeView(
    int Id,
    string Name,
    string? Device,
    DateOnly IssuedOn,
    DateOnly? ExpiresOn,
    string? Note,
    string Code,
    DateTime CreatedAtUtc,
    string CreatedBy);

/// <summary>The newest codes, and how many there are in all.</summary>
public sealed record OfflineCodeList(IReadOnlyList<OfflineCodeView> Codes, int Total);

public sealed record OfflineCodeInput(string? Code, string? Note);

/// <summary>A line of the log the seller's own tools keep.</summary>
public sealed record OfflineLogLine(string? Code, string? Note, DateTimeOffset? At);

public sealed record OfflineLogInput(IReadOnlyList<OfflineLogLine>? Codes);

/// <summary>Known: kept before (or twice in the file). Refused: not a code signed with the seller's key.</summary>
public sealed record OfflineImportResult(int Added, int Known, int Refused);

/// <summary>
/// The offline copy, run from the platform site: the seller's key (kept sealed), the activation codes
/// made with it, and the file customers get. Codes are signed in the browser, so neither the key nor
/// its passphrase reaches this server; what does is checked with the public key before it is kept.
/// </summary>
public sealed class OfflineCopyService(
    EduCoreDbContext db, CentreLocks locks, AuditLog audit, TimeProvider clock, OfflinePublicKey publicKey)
{
    /// <summary>Codes sent to the page; the search there covers these.</summary>
    public const int MaxListed = 2000;

    /// <summary>Lines of an old log taken in at once.</summary>
    public const int MaxImported = 5000;

    private readonly OfflineCodeReader _reader = new(publicKey);

    public async Task<OfflineOverview> OverviewAsync(CancellationToken cancellationToken = default)
    {
        var key = await db.OfflineSigningKeys.AsNoTracking()
            .Select(k => new OfflineKeyView(k.Iterations, k.Salt, k.Iv, k.Cipher, k.UpdatedAtUtc, k.UpdatedByName))
            .SingleOrDefaultAsync(cancellationToken);
        // Without the bytes: they are read only for a download.
        var package = await db.OfflinePackages.AsNoTracking()
            .Select(p => new OfflinePackageView(p.FileName, p.Size, p.Sha256, p.UploadedAtUtc, p.UploadedByName))
            .SingleOrDefaultAsync(cancellationToken);
        return new OfflineOverview(publicKey, key, package);
    }

    // ---- The seller's key -----------------------------------------------------------------------

    public async Task<Result<OfflineOverview>> SetKeyAsync(OfflineKeyInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);
        if (input is not { Iterations: { } iterations, Salt: { } salt, Iv: { } iv, Cipher: { } cipher, Proof: { } proof })
        {
            return Result<OfflineOverview>.Invalid("key", ErrorCodes.Required);
        }

        if (iterations is < OfflineSigningKey.MinIterations or > OfflineSigningKey.MaxIterations
            || salt.Length is < OfflineSigningKey.MinSaltBytes or > OfflineSigningKey.MaxSaltBytes
            || iv.Length != OfflineSigningKey.IvBytes
            || cipher.Length is < OfflineSigningKey.MinCipherBytes or > OfflineSigningKey.MaxCipherBytes)
        {
            return Result<OfflineOverview>.Invalid("key", ErrorCodes.OutOfRange);
        }

        if (!publicKey.Verifies(Encoding.UTF8.GetBytes(SealedText(iterations, salt, iv, cipher)), proof))
        {
            return Result<OfflineOverview>.Invalid("key", ErrorCodes.WrongKey);
        }

        return await ChangeAsync("key", async ct =>
        {
            var key = await db.OfflineSigningKeys.SingleOrDefaultAsync(ct);
            if (key is null)
            {
                key = new OfflineSigningKey();
                db.OfflineSigningKeys.Add(key);
            }

            (key.Iterations, key.Salt, key.Iv, key.Cipher) = (iterations, salt, iv, cipher);
            (key.UpdatedAtUtc, key.UpdatedByName) = (Now, actor.Name);
            audit.Record(AuditActions.OfflineKeySet, "offline_key", null);
            await db.SaveChangesAsync(ct);
            return Result<OfflineOverview>.Ok(await OverviewAsync(ct));
        }, cancellationToken);
    }

    /// <summary>Takes the sealed key off the site. Codes already made keep working.</summary>
    public Task<Result<OfflineOverview>> RemoveKeyAsync(CancellationToken cancellationToken = default) =>
        ChangeAsync("key", async ct =>
        {
            if (await db.OfflineSigningKeys.SingleOrDefaultAsync(ct) is { } key)
            {
                db.OfflineSigningKeys.Remove(key);
                audit.Record(AuditActions.OfflineKeyRemoved, "offline_key", null);
                await db.SaveChangesAsync(ct);
            }

            return Result<OfflineOverview>.Ok(await OverviewAsync(ct));
        }, cancellationToken);

    /// <summary>What the proof signs. It starts unlike a code's payload (JSON), so neither passes for the other.</summary>
    private static string SealedText(int iterations, byte[] salt, byte[] iv, byte[] cipher) => string.Create(
        CultureInfo.InvariantCulture,
        $"EK1.{iterations}.{Base64Url.EncodeToString(salt)}.{Base64Url.EncodeToString(iv)}.{Base64Url.EncodeToString(cipher)}");

    // ---- Codes ----------------------------------------------------------------------------------

    public async Task<OfflineCodeList> CodesAsync(CancellationToken cancellationToken = default)
    {
        var total = await db.OfflineCodes.CountAsync(cancellationToken);
        var codes = await db.OfflineCodes.AsNoTracking()
            .OrderByDescending(c => c.CreatedAtUtc).ThenByDescending(c => c.Id)
            .Take(MaxListed)
            .ToListAsync(cancellationToken);
        return new OfflineCodeList([.. codes.Select(View)], total);
    }

    /// <summary>Keeps a code the browser has just signed; the page shows it only once it is kept.</summary>
    public async Task<Result<OfflineCodeView>> AddCodeAsync(OfflineCodeInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);
        var errors = new ValidationErrors();
        var note = Input.OptionalText(input.Note, OfflineCode.NoteMaxLength, "note", errors);
        var licence = string.IsNullOrWhiteSpace(input.Code) ? null : _reader.Read(input.Code);
        if (licence is null)
        {
            errors.Add("code", string.IsNullOrWhiteSpace(input.Code) ? ErrorCodes.Required : ErrorCodes.InvalidCode);
        }

        if (errors.Any)
        {
            return Result<OfflineCodeView>.Invalid(errors);
        }

        return await ChangeAsync("code", async ct =>
        {
            if (await db.OfflineCodes.AnyAsync(c => c.LicenceId == licence!.Id, ct))
            {
                return Result<OfflineCodeView>.Conflict("code", ErrorCodes.Duplicate);
            }

            var code = Row(licence!, input.Code!, note, Now, actor);
            db.OfflineCodes.Add(code);
            await db.SaveChangesAsync(ct);
            await audit.RecordNowAsync(
                AuditActions.OfflineCodeMade, "offline_code", code.Id, new { name = code.CustomerName, device = code.DeviceId, expires = code.ExpiresOn }, ct);
            return Result<OfflineCodeView>.Ok(View(code));
        }, cancellationToken);
    }

    /// <summary>Takes in the log the seller's own tools kept, so every code is in one place. Safe to repeat.</summary>
    public async Task<Result<OfflineImportResult>> ImportAsync(OfflineLogInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);
        if (input.Codes is not { Count: > 0 } lines)
        {
            return Result<OfflineImportResult>.Invalid("codes", ErrorCodes.Required);
        }

        if (lines.Count > MaxImported)
        {
            return Result<OfflineImportResult>.Invalid("codes", ErrorCodes.TooMany);
        }

        var read = lines
            .Select(line => (Line: line, Licence: string.IsNullOrWhiteSpace(line?.Code) ? null : _reader.Read(line.Code)))
            .ToList();
        var good = read.Where(r => r.Licence is not null).ToList();

        return await ChangeAsync("codes", async ct =>
        {
            var known = (await db.OfflineCodes.Select(c => c.LicenceId).ToListAsync(ct)).ToHashSet();
            var added = 0;
            foreach (var (line, licence) in good)
            {
                if (known.Add(licence!.Id))
                {
                    var note = line.Note?.Trim() is { Length: > 0 } text ? text[..Math.Min(text.Length, OfflineCode.NoteMaxLength)] : null;
                    var at = line.At?.UtcDateTime ?? licence.Issued.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
                    db.OfflineCodes.Add(Row(licence, line.Code!, note, at, actor));
                    added++;
                }
            }

            if (added > 0)
            {
                audit.Record(AuditActions.OfflineCodesImported, "offline_code", null, new { count = added });
                await db.SaveChangesAsync(ct);
            }

            return Result<OfflineImportResult>.Ok(new OfflineImportResult(added, good.Count - added, read.Count - good.Count));
        }, cancellationToken);
    }

    private static OfflineCode Row(OfflineLicence licence, string code, string? note, DateTime atUtc, Actor actor) => new()
    {
        LicenceId = licence.Id,
        CustomerName = licence.Name,
        DeviceId = licence.Device,
        IssuedOn = licence.Issued,
        ExpiresOn = licence.Expires,
        Note = note,
        Code = OfflineCodeReader.Clean(code),
        CreatedAtUtc = WholeSeconds(atUtc),
        CreatedByName = actor.Name,
    };

    private static OfflineCodeView View(OfflineCode c) => new(
        c.Id, c.CustomerName, c.DeviceId, c.IssuedOn, c.ExpiresOn, c.Note, c.Code, c.CreatedAtUtc, c.CreatedByName);

    // ---- The file customers get -----------------------------------------------------------------

    /// <summary>Replaces the copy customers get with this one, once it is seen to be a copy.</summary>
    public async Task<Result<OfflineOverview>> SetPackageAsync(byte[]? data, string? fileName, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (data is null)
        {
            return Result<OfflineOverview>.Invalid("file", ErrorCodes.Required);
        }

        if (OfflinePackageFile.Problem(data) is { } problem)
        {
            return Result<OfflineOverview>.Invalid("file", problem);
        }

        var name = OfflinePackageFile.SafeName(fileName);
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(data));
        return await ChangeAsync("file", async ct =>
        {
            var package = await db.OfflinePackages.SingleOrDefaultAsync(ct);
            if (package is null)
            {
                package = new OfflinePackage();
                db.OfflinePackages.Add(package);
            }

            (package.FileName, package.Size, package.Sha256, package.Data) = (name, data.Length, sha256, data);
            (package.UploadedAtUtc, package.UploadedByName) = (Now, actor.Name);
            audit.Record(AuditActions.OfflinePackageSet, "offline_package", name, new { size = data.Length, sha256 });
            await db.SaveChangesAsync(ct);
            return Result<OfflineOverview>.Ok(await OverviewAsync(ct));
        }, cancellationToken);
    }

    /// <summary>The current copy's name and bytes; null before one is uploaded.</summary>
    public async Task<(string FileName, byte[] Data)?> PackageAsync(CancellationToken cancellationToken = default)
    {
        var package = await db.OfflinePackages.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return package is null ? null : (package.FileName, package.Data);
    }

    /// <summary>One change at a time, so two people replacing the key or the file do not collide.</summary>
    private Task<Result<T>> ChangeAsync<T>(string field, Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken) =>
        locks.RunPlatformAsync(CentreLocks.OfflineCopies, field, work, cancellationToken);

    private DateTime Now => WholeSeconds(clock.GetUtcNow().UtcDateTime);

    /// <summary>As the column keeps it, so an answer is the same before and after it is saved.</summary>
    private static DateTime WholeSeconds(DateTime value) => value.AddTicks(-(value.Ticks % TimeSpan.TicksPerSecond));
}
