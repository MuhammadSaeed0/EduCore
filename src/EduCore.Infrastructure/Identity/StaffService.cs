using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Identity;

/// <param name="Permissions">Keys of what the account may do (<see cref="StaffPermissions"/>); every key for a manager.</param>
/// <param name="Level">For a manager: owner, master or manager (<see cref="ManagerLevels"/>); null for an employee.</param>
/// <param name="TitleId">For an employee: the job title whose permissions they have, if any.</param>
public sealed record StaffView(
    int Id,
    string FullName,
    string? Email,
    string? Phone,
    string Role,
    bool IsActive,
    IReadOnlyList<string> Permissions,
    string? Level = null,
    int? TitleId = null,
    string? TitleName = null);

/// <param name="TitleId">For an employee: a job title to start with (its permissions); otherwise the front desk's.</param>
public sealed record NewStaffInput(string? FullName, string? Email, string? Phone, string? Role, string? Password, int? TitleId = null);

public sealed record StaffDetailsInput(string? FullName, string? Email, string? Phone);

public sealed record StaffRoleInput(string? Role);

public sealed record StaffActiveInput(bool? Active);

/// <summary>The whole set of an employee's permissions, as keys; what is left out is taken away.</summary>
public sealed record StaffPermissionsInput(IReadOnlyList<string>? Permissions);

public sealed record StaffMasterInput(bool? Master);

/// <summary>A job title for an employee, or null for permissions of their own.</summary>
public sealed record StaffTitleInput(int? TitleId);

/// <summary>
/// The staff accounts of the request's centre, managed by its managers: add a manager or an
/// employee with a temporary password, edit the details, change the role, deactivate or reactivate,
/// reset the password to a new temporary one, and delete an account that recorded nothing (rows of money or
/// settings name the account that made them, so such an account is deactivated instead).
/// <para>
/// Who may change whom: every manager runs the employees; only a master manager adds or changes
/// managers; only the owner (the centre's first manager) makes a manager a master or takes it back,
/// and changes other masters; nobody changes the owner. A manager never changes their own account
/// here (they use their own password page), so a centre always keeps the manager making the change.
/// </para>
/// Changes that should end a person's sessions (role, deactivation, new password) change the
/// security stamp, so open sessions end at their next stamp check.
/// </summary>
public sealed class StaffService(
    UserManager<ApplicationUser> users,
    UserAccountService accounts,
    EduCoreDbContext db,
    ITenantContext tenant,
    AuditLog audit,
    CentreLocks locks,
    LimitService limits)
{
    /// <summary>The account being changed, its role, and the manager making the change.</summary>
    private sealed record Change(ApplicationUser User, string Role, ManagerLevel Actor);

    public async Task<IReadOnlyList<StaffView>> ListAsync(CancellationToken cancellationToken = default)
    {
        var centreId = tenant.CentreId;
        var rows = await db.Users.AsNoTracking()
            .Where(u => u.CentreId == centreId && u.TeacherId == null)
            .OrderByDescending(u => u.IsActive).ThenBy(u => u.FullName).ThenBy(u => u.Id)
            .Select(u => new
            {
                u.Id,
                u.FullName,
                u.Email,
                u.PhoneNumber,
                u.IsActive,
                u.Permissions,
                u.ManagerLevel,
                u.TitleId,
                TitleName = db.StaffTitles.Where(t => t.Id == u.TitleId).Select(t => t.Name).FirstOrDefault(),
                Role = db.UserRoles.Where(ur => ur.UserId == u.Id)
                    .Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(u => View(
            u.Id, u.FullName, u.Email, u.PhoneNumber, u.Role ?? "", u.IsActive, u.Permissions, u.ManagerLevel, u.TitleId, u.TitleName))];
    }

    private static StaffView View(
        int id, string fullName, string? email, string? phone, string role, bool active,
        StaffRights permissions, ManagerLevel level, int? titleId, string? titleName)
    {
        var manager = role == Roles.Manager;
        return new StaffView(
            id, fullName, email, phone, role, active,
            StaffPermissions.Keys(manager ? StaffPermissions.Everything : permissions),
            manager ? ManagerLevels.Key(level) : null,
            manager ? null : titleId,
            manager ? null : titleName);
    }

    public async Task<Result<StaffView>> AddAsync(NewStaffInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var fullName = Input.RequiredText(input.FullName, ApplicationUser.FullNameMaxLength, "fullName", errors);
        var role = CentreRole(input.Role, errors);
        if (string.IsNullOrEmpty(input.Password))
        {
            errors.Add("password", ErrorCodes.Required);
        }

        if (errors.Any)
        {
            return Result<StaffView>.Invalid(errors);
        }

        return await locks.RunAsync(CentreLocks.Staff, exclusive: true, "id", async ct =>
        {
            if (await ActorLevelAsync(actorId, ct) is not { } actor)
            {
                return Result<StaffView>.Conflict("id", ErrorCodes.NotManager);
            }

            if (role == Roles.Manager && !ManagerLevels.IsMaster(actor))
            {
                return Result<StaffView>.Conflict("role", ErrorCodes.NotMaster);
            }

            StaffTitle? title = null;
            if (role == Roles.Employee && input.TitleId is { } titleId)
            {
                title = await db.StaffTitles.FirstOrDefaultAsync(t => t.Id == titleId, ct);
                if (title is null)
                {
                    return Result<StaffView>.Invalid("titleId", ErrorCodes.NotFound);
                }
            }

            if (await limits.RefusalAsync(LimitKeys.Staff, 1, ct) is { } refusal)
            {
                return Result<StaffView>.LimitReached(refusal);
            }

            return await CreateAsync(fullName, role!, title, input, errors, ct);
        }, cancellationToken);
    }

    private async Task<Result<StaffView>> CreateAsync(
        string fullName, string role, StaffTitle? title, NewStaffInput input, ValidationErrors errors, CancellationToken cancellationToken)
    {
        var result = await accounts.CreateCentreUserAsync(
            tenant.CentreId, new NewUser(fullName, input.Email, input.Phone, input.Password!, role, MustChangePassword: true), cancellationToken);
        if (!result.Succeeded)
        {
            foreach (var (field, code) in result.Errors.Select(AccountErrors.ToField).Distinct())
            {
                errors.Add(field, code);
            }

            return Result<StaffView>.Invalid(errors);
        }

        var user = result.User!;
        if (title is not null)
        {
            user.TitleId = title.Id;
            user.Permissions = title.Permissions;
            Check(await users.UpdateAsync(user));
        }

        await audit.RecordNowAsync(
            AuditActions.StaffAdded, "user", user.Id, new { user.FullName, Role = role, Title = title?.Name }, cancellationToken);
        return Result<StaffView>.Ok(View(
            user.Id, user.FullName, user.Email, user.PhoneNumber, role, user.IsActive, user.Permissions, user.ManagerLevel, title?.Id, title?.Name));
    }

    public Task<Result<StaffView>> UpdateAsync(int id, StaffDetailsInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return ChangeAsync(id, actorId, async change =>
        {
            var user = change.User;
            var profile = await accounts.UpdateProfileAsync(user, input.FullName, input.Email, input.Phone, cancellationToken);
            if (profile.Errors.Count > 0)
            {
                var errors = new ValidationErrors();
                foreach (var (field, code) in profile.Errors.Select(AccountErrors.ToField).Distinct())
                {
                    errors.Add(field, code);
                }

                return Result<StaffView>.Invalid(errors);
            }

            if (profile.Changed.Count > 0)
            {
                Check(await users.UpdateAsync(user));
                await audit.RecordNowAsync(AuditActions.StaffUpdated, "user", user.Id, new { user.FullName, profile.Changed }, cancellationToken);
            }

            return null;
        }, cancellationToken);
    }

    /// <summary>Deletes an account; the answer is the account as it was.</summary>
    public async Task<Result<StaffView>> DeleteAsync(int id, int actorId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await ChangeAsync(id, actorId, async change =>
            {
                var user = change.User;
                var view = View(
                    user.Id, user.FullName, user.Email, user.PhoneNumber, change.Role, user.IsActive,
                    user.Permissions, user.ManagerLevel, user.TitleId, null);
                Check(await users.DeleteAsync(user));
                await audit.RecordNowAsync(AuditActions.StaffRemoved, "user", id, new { user.FullName }, cancellationToken);
                return Result<StaffView>.Ok(view);
            }, cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsReferenceViolation(exception))
        {
            return Result<StaffView>.Conflict("id", ErrorCodes.HasRecords);
        }
    }

    public async Task<Result<StaffView>> SetRoleAsync(int id, StaffRoleInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var role = CentreRole(input.Role, errors);
        if (errors.Any)
        {
            return Result<StaffView>.Invalid(errors);
        }

        return await ChangeAsync(id, actorId, async change =>
        {
            var (user, current, actor) = change;
            if (current == role)
            {
                return null;
            }

            // Making an employee a manager is a change to the managers.
            if (role == Roles.Manager && !ManagerLevels.IsMaster(actor))
            {
                return Result<StaffView>.Conflict("role", ErrorCodes.NotMaster);
            }

            Check(await users.RemoveFromRoleAsync(user, current));
            Check(await users.AddToRoleAsync(user, role!));
            user.ManagerLevel = ManagerLevel.Manager;
            user.TitleId = null;
            Check(await users.UpdateAsync(user));
            Check(await users.UpdateSecurityStampAsync(user));
            await audit.RecordNowAsync(AuditActions.StaffRoleSet, "user", user.Id, new { user.FullName, From = current, To = role }, cancellationToken);
            return null;
        }, cancellationToken);
    }

    /// <summary>The owner makes a manager a master manager, or an ordinary manager again.</summary>
    public async Task<Result<StaffView>> SetMasterAsync(int id, StaffMasterInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Master is not { } master)
        {
            return Result<StaffView>.Invalid("master", ErrorCodes.Required);
        }

        return await ChangeAsync(id, actorId, async change =>
        {
            var (user, current, actor) = change;
            if (actor != ManagerLevel.Owner)
            {
                return Result<StaffView>.Conflict("id", ErrorCodes.NotOwner);
            }

            if (current != Roles.Manager)
            {
                return Result<StaffView>.Conflict("id", ErrorCodes.IsEmployee);
            }

            var wanted = master ? ManagerLevel.Master : ManagerLevel.Manager;
            if (user.ManagerLevel == wanted)
            {
                return null;
            }

            user.ManagerLevel = wanted;
            Check(await users.UpdateAsync(user));
            await audit.RecordNowAsync(AuditActions.StaffMasterSet, "user", user.Id, new { user.FullName, Master = master }, cancellationToken);
            return null;
        }, cancellationToken);
    }

    public async Task<Result<StaffView>> SetActiveAsync(int id, StaffActiveInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Active is not { } active)
        {
            return Result<StaffView>.Invalid("active", ErrorCodes.Required);
        }

        return await ChangeAsync(id, actorId, async change =>
        {
            var user = change.User;
            if (user.IsActive == active)
            {
                return null;
            }

            if (active && await limits.ReturnRefusalAsync(LimitKeys.Staff, cancellationToken) is { } refusal)
            {
                return Result<StaffView>.LimitReached(refusal);
            }

            user.IsActive = active;
            Check(await users.UpdateAsync(user));
            Check(await users.UpdateSecurityStampAsync(user));
            await audit.RecordNowAsync(
                active ? AuditActions.StaffReactivated : AuditActions.StaffDeactivated, "user", user.Id, new { user.FullName }, cancellationToken);
            return null;
        }, cancellationToken);
    }

    /// <summary>Replaces a forgotten password with a temporary one (<see cref="UserAccountService.ResetPasswordAsync"/>).</summary>
    public async Task<Result<TemporaryPassword>> ResetPasswordAsync(int id, int actorId, CancellationToken cancellationToken = default)
    {
        TemporaryPassword? temporary = null;
        var result = await ChangeAsync(id, actorId, async change =>
        {
            var user = change.User;
            temporary = await accounts.ResetPasswordAsync(user);
            await audit.RecordNowAsync(AuditActions.StaffPasswordSet, "user", user.Id, new { user.FullName }, cancellationToken);
            return null;
        }, cancellationToken);
        return result.Succeeded ? Result<TemporaryPassword>.Ok(temporary!) : result.As<TemporaryPassword>();
    }

    /// <summary>
    /// Replaces what an employee may do, as their own set (any job title is taken off). Managers
    /// have everything, so their accounts take no set. No sign-out is needed: every request reads
    /// the permissions again (<see cref="StaffAccess"/>).
    /// </summary>
    public async Task<Result<StaffView>> SetPermissionsAsync(int id, StaffPermissionsInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Permissions is not { } keys)
        {
            return Result<StaffView>.Invalid("permissions", ErrorCodes.Required);
        }

        var wanted = StaffRights.None;
        foreach (var key in keys)
        {
            if (StaffPermissions.FromKey(key) is not { } permission)
            {
                return Result<StaffView>.Invalid("permissions", ErrorCodes.OutOfRange);
            }

            wanted |= permission;
        }

        return await ChangeAsync(id, actorId, async change =>
        {
            var (user, current, _) = change;
            if (current != Roles.Employee)
            {
                return Result<StaffView>.Conflict("id", ErrorCodes.IsManager);
            }

            var before = user.Permissions & StaffPermissions.Everything;
            if (before == wanted && user.TitleId is null)
            {
                return null;
            }

            user.Permissions = wanted;
            user.TitleId = null;
            Check(await users.UpdateAsync(user));
            await audit.RecordNowAsync(AuditActions.StaffPermissionsSet, "user", user.Id, new
            {
                user.FullName,
                Added = StaffPermissions.Keys(wanted & ~before),
                Removed = StaffPermissions.Keys(before & ~wanted),
            }, cancellationToken);
            return null;
        }, cancellationToken);
    }

    /// <summary>
    /// Gives an employee a job title, so they have its permissions; null takes the title off and
    /// leaves them its permissions as their own.
    /// </summary>
    public async Task<Result<StaffView>> SetTitleAsync(int id, StaffTitleInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        return await ChangeAsync(id, actorId, async change =>
        {
            var (user, current, _) = change;
            if (current != Roles.Employee)
            {
                return Result<StaffView>.Conflict("id", ErrorCodes.IsManager);
            }

            if (user.TitleId == input.TitleId)
            {
                return null;
            }

            StaffTitle? title = null;
            if (input.TitleId is { } titleId)
            {
                title = await db.StaffTitles.FirstOrDefaultAsync(t => t.Id == titleId, cancellationToken);
                if (title is null)
                {
                    return Result<StaffView>.Invalid("titleId", ErrorCodes.NotFound);
                }

                user.Permissions = title.Permissions;
            }

            user.TitleId = title?.Id;
            Check(await users.UpdateAsync(user));
            await audit.RecordNowAsync(AuditActions.StaffTitleSet, "user", user.Id, new { user.FullName, Title = title?.Name }, cancellationToken);
            return null;
        }, cancellationToken);
    }

    /// <summary>
    /// Loads a staff member of this centre (not the actor) and applies a change; null from the change
    /// means done (the account is read again), anything else is the answer. The actor must be allowed
    /// to change that account at all (see the class). Changes run one at a time per centre, and each
    /// first checks the actor again: two managers changing each other at once cannot both succeed.
    /// </summary>
    private Task<Result<StaffView>> ChangeAsync(
        int id, int actorId, Func<Change, Task<Result<StaffView>?>> change, CancellationToken cancellationToken) =>
        locks.RunAsync(CentreLocks.Staff, exclusive: true, "id", ct => ChangeLockedAsync(id, actorId, change, ct), cancellationToken);

    private async Task<Result<StaffView>> ChangeLockedAsync(
        int id, int actorId, Func<Change, Task<Result<StaffView>?>> change, CancellationToken cancellationToken)
    {
        var centreId = tenant.CentreId;
        if (await ActorLevelAsync(actorId, cancellationToken) is not { } actor)
        {
            return Result<StaffView>.Conflict("id", ErrorCodes.NotManager);
        }

        // Teachers' accounts are run from the teacher's page (TeacherAccountService), not here.
        var user = await users.Users.FirstOrDefaultAsync(u => u.Id == id && u.CentreId == centreId && u.TeacherId == null, cancellationToken);
        if (user is null)
        {
            return Result<StaffView>.NotFound();
        }

        if (user.Id == actorId)
        {
            return Result<StaffView>.Conflict("id", ErrorCodes.Self);
        }

        var current = (await users.GetRolesAsync(user)).FirstOrDefault(Roles.CentreRoles.Contains) ?? "";
        if (current == Roles.Manager)
        {
            if (user.ManagerLevel == ManagerLevel.Owner)
            {
                return Result<StaffView>.Conflict("id", ErrorCodes.IsOwner);
            }

            if (user.ManagerLevel == ManagerLevel.Master && actor != ManagerLevel.Owner)
            {
                return Result<StaffView>.Conflict("id", ErrorCodes.NotOwner);
            }

            if (!ManagerLevels.IsMaster(actor))
            {
                return Result<StaffView>.Conflict("id", ErrorCodes.NotMaster);
            }
        }

        if (await change(new Change(user, current, actor)) is { } answer)
        {
            return answer;
        }

        var view = (await ListAsync(cancellationToken)).Single(s => s.Id == id);
        return Result<StaffView>.Ok(view);
    }

    /// <summary>
    /// The signed-in person's level if they are still an active manager of this centre (checked
    /// under the staff lock), otherwise null.
    /// </summary>
    private async Task<ManagerLevel?> ActorLevelAsync(int actorId, CancellationToken cancellationToken)
    {
        var centreId = tenant.CentreId;
        var actor = await users.Users.FirstOrDefaultAsync(u => u.Id == actorId && u.CentreId == centreId && u.IsActive, cancellationToken);
        return actor is not null && await users.IsInRoleAsync(actor, Roles.Manager) ? actor.ManagerLevel : null;
    }

    private static string? CentreRole(string? value, ValidationErrors errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add("role", ErrorCodes.Required);
            return null;
        }

        var role = Roles.CentreRoles.FirstOrDefault(r => string.Equals(r, value.Trim(), StringComparison.Ordinal));
        if (role is null)
        {
            errors.Add("role", ErrorCodes.OutOfRange);
        }

        return role;
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Identity refused a staff change: " + string.Join(", ", result.Errors.Select(e => e.Code)));
        }
    }
}
