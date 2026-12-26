using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Identity;

public sealed record ManagerInput(string? FullName, string? Email, string? Phone);

public sealed record ManagerActiveInput(bool? Active);

/// <summary>
/// Changes to a centre's manager accounts made by the platform. Runs in a scope bound to the
/// centre, under the same lock as the centre's own staff changes. Only managers of that centre are
/// found; employees and other centres' accounts read as missing. An account that recorded money or
/// settings cannot be deleted, because those rows name it: it is deactivated instead.
/// </summary>
public sealed class CentreManagerService(
    UserManager<ApplicationUser> users,
    UserAccountService accounts,
    ITenantContext tenant,
    AuditLog audit,
    CentreLocks locks)
{
    public Task<Result<bool>> UpdateAsync(int userId, ManagerInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ChangeAsync(userId, async user =>
        {
            var profile = await accounts.UpdateProfileAsync(user, input.FullName, input.Email, input.Phone, cancellationToken);
            var errors = new ValidationErrors();
            foreach (var (field, code) in profile.Errors.Select(AccountErrors.ToField).Distinct())
            {
                errors.Add(field, code);
            }

            if (errors.Any)
            {
                return Result<bool>.Invalid(errors);
            }

            if (profile.Changed.Count == 0)
            {
                return Result<bool>.Ok(true);
            }

            Check(await users.UpdateAsync(user));
            await audit.RecordNowAsync(AuditActions.ManagerUpdated, "user", user.Id, new { user.FullName, profile.Changed }, cancellationToken);
            return Result<bool>.Ok(true);
        }, cancellationToken);
    }

    /// <summary>Replaces a forgotten password with a temporary one (<see cref="UserAccountService.ResetPasswordAsync"/>).</summary>
    public async Task<Result<TemporaryPassword>> ResetPasswordAsync(int userId, CancellationToken cancellationToken = default)
    {
        TemporaryPassword? temporary = null;
        var result = await ChangeAsync(userId, async user =>
        {
            temporary = await accounts.ResetPasswordAsync(user);
            await audit.RecordNowAsync(AuditActions.ManagerPasswordSet, "user", user.Id, new { user.FullName }, cancellationToken);
            return Result<bool>.Ok(true);
        }, cancellationToken);
        return result.Succeeded ? Result<TemporaryPassword>.Ok(temporary!) : result.As<TemporaryPassword>();
    }

    public Task<Result<bool>> SetActiveAsync(int userId, ManagerActiveInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Active is not { } active)
        {
            return Task.FromResult(Result<bool>.Invalid("active", ErrorCodes.Required));
        }

        return ChangeAsync(userId, async user =>
        {
            if (user.IsActive != active)
            {
                user.IsActive = active;
                Check(await users.UpdateAsync(user));
                Check(await users.UpdateSecurityStampAsync(user));
                await audit.RecordNowAsync(
                    active ? AuditActions.ManagerReactivated : AuditActions.ManagerDeactivated, "user", user.Id, new { user.FullName }, cancellationToken);
            }

            return Result<bool>.Ok(true);
        }, cancellationToken);
    }

    /// <summary>
    /// Makes a manager the centre's owner, e.g. when the owner left. The previous owner stays a
    /// master manager.
    /// </summary>
    public Task<Result<bool>> SetOwnerAsync(int userId, CancellationToken cancellationToken = default) =>
        ChangeAsync(userId, async user =>
        {
            if (user.ManagerLevel == ManagerLevel.Owner)
            {
                return Result<bool>.Ok(true);
            }

            var centreId = tenant.CentreId;
            var previous = await users.Users.FirstOrDefaultAsync(
                u => u.CentreId == centreId && u.ManagerLevel == ManagerLevel.Owner, cancellationToken);
            if (previous is not null)
            {
                previous.ManagerLevel = ManagerLevel.Master;
                Check(await users.UpdateAsync(previous));
            }

            user.ManagerLevel = ManagerLevel.Owner;
            Check(await users.UpdateAsync(user));
            await audit.RecordNowAsync(
                AuditActions.ManagerOwnerSet, "user", user.Id, new { user.FullName, Previous = previous?.FullName }, cancellationToken);
            return Result<bool>.Ok(true);
        }, cancellationToken);

    public async Task<Result<bool>> DeleteAsync(int userId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await ChangeAsync(userId, async user =>
            {
                Check(await users.DeleteAsync(user));
                await audit.RecordNowAsync(AuditActions.ManagerRemoved, "user", userId, new { user.FullName }, cancellationToken);
                return Result<bool>.Ok(true);
            }, cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsReferenceViolation(exception))
        {
            return Result<bool>.Conflict("id", ErrorCodes.HasRecords);
        }
    }

    private Task<Result<bool>> ChangeAsync(int userId, Func<ApplicationUser, Task<Result<bool>>> change, CancellationToken cancellationToken) =>
        locks.RunAsync(CentreLocks.Staff, exclusive: true, "id", async ct =>
        {
            var centreId = tenant.CentreId;
            var user = await users.Users.FirstOrDefaultAsync(u => u.Id == userId && u.CentreId == centreId, ct);
            return user is null || !await users.IsInRoleAsync(user, Roles.Manager)
                ? Result<bool>.NotFound()
                : await change(user);
        }, cancellationToken);

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Identity refused a manager change: " + string.Join(", ", result.Errors.Select(e => e.Code)));
        }
    }
}
