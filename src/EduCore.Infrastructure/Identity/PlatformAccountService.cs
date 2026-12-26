using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Identity;

/// <param name="Level">owner, full, centres or viewer (<see cref="PlatformLevels"/>).</param>
public sealed record PlatformAccountView(int Id, string FullName, string? Email, string Level, bool IsActive, DateTime CreatedAtUtc);

/// <param name="Level">full, centres or viewer.</param>
public sealed record NewPlatformAccountInput(string? FullName, string? Email, string? Password, string? Level);

/// <param name="Level">Null keeps the current level.</param>
public sealed record PlatformAccountInput(string? FullName, string? Email, string? Level);

public sealed record PlatformAccountActiveInput(bool? Active);

/// <summary>
/// The platform's own accounts (accounts with no centre), managed by the accounts with full access:
/// add one with an e-mail and a temporary password, choose its level (<see cref="PlatformLevels"/>),
/// edit it, reset its password to a new temporary one, deactivate or reactivate it, and delete one that recorded nothing (rows such as the
/// platform's billing name the account that made them, so such an account is deactivated instead).
/// <para>
/// Who may change whom: every account with full access runs the operators and the viewers; only the
/// platform's owner gives full access, takes it back and changes the other full accounts; nobody
/// changes the owner, and nobody changes their own account here (they use their own password page),
/// so the platform always keeps its owner.
/// </para>
/// Changes run one at a time for the whole platform and each first checks the actor again, so an
/// account whose access was just taken away cannot slip one in. A new level, a deactivation or a new
/// password changes the security stamp, so the person's open sessions end at their next stamp check.
/// </summary>
public sealed class PlatformAccountService(
    UserManager<ApplicationUser> users,
    UserAccountService accounts,
    EduCoreDbContext db,
    AuditLog audit,
    CentreLocks locks)
{
    /// <summary>The account being changed and its level, and whether the actor owns the platform.</summary>
    private sealed record Change(ApplicationUser User, string Level, bool ActorIsOwner);

    /// <summary>Every platform account: the active ones first, then by level and name.</summary>
    public async Task<IReadOnlyList<PlatformAccountView>> ListAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.Users.AsNoTracking()
            .Where(u => u.CentreId == null)
            .Select(u => new { u.Id, u.FullName, u.Email, u.IsActive, u.ManagerLevel, u.CreatedAtUtc })
            .ToListAsync(cancellationToken);
        var roles = (await (
                from ur in db.UserRoles
                join r in db.Roles on ur.RoleId equals r.Id
                join u in db.Users on ur.UserId equals u.Id
                where u.CentreId == null
                select new { ur.UserId, r.Name })
            .ToListAsync(cancellationToken))
            .ToLookup(x => x.UserId, x => x.Name!);

        return [.. rows
            .Select(u => new PlatformAccountView(
                u.Id, u.FullName, u.Email, PlatformLevels.Of(u.ManagerLevel, [.. roles[u.Id]]), u.IsActive, u.CreatedAtUtc))
            .OrderByDescending(a => a.IsActive)
            .ThenBy(a => Rank(a.Level))
            .ThenBy(a => a.FullName, StringComparer.Ordinal)
            .ThenBy(a => a.Id)];
    }

    public async Task<Result<PlatformAccountView>> AddAsync(NewPlatformAccountInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var fullName = Input.RequiredText(input.FullName, ApplicationUser.FullNameMaxLength, "fullName", errors);
        var level = AssignableLevel(input.Level, required: true, errors);
        if (string.IsNullOrEmpty(input.Password))
        {
            errors.Add("password", ErrorCodes.Required);
        }

        if (errors.Any)
        {
            return Result<PlatformAccountView>.Invalid(errors);
        }

        return await locks.RunPlatformAsync(CentreLocks.PlatformAccounts, "id", async ct =>
        {
            if (await ActorAsync(actorId, ct) is not { } actor)
            {
                return Result<PlatformAccountView>.Conflict("id", ErrorCodes.NotFullAdmin);
            }

            if (level == PlatformLevels.Full && actor.ManagerLevel != ManagerLevel.Owner)
            {
                return Result<PlatformAccountView>.Conflict("level", ErrorCodes.NotOwner);
            }

            var result = await accounts.CreatePlatformAdminAsync(
                new NewUser(fullName, input.Email, null, input.Password!, Roles.PlatformAdmin, MustChangePassword: true), ct);
            if (!result.Succeeded)
            {
                var failures = new ValidationErrors();
                foreach (var (field, code) in result.Errors.Select(AccountErrors.ToField).Distinct())
                {
                    failures.Add(field, code);
                }

                return Result<PlatformAccountView>.Invalid(failures);
            }

            // In the same transaction as the account: it never exists without the level it was given.
            var user = result.User!;
            if (PlatformLevels.ExtraRole(level!) is { } role)
            {
                Check(await users.AddToRoleAsync(user, role));
            }

            await audit.RecordNowAsync(AuditActions.AccountAdded, "user", user.Id, new { user.FullName, Level = level }, ct);
            return Result<PlatformAccountView>.Ok((await ListAsync(ct)).Single(a => a.Id == user.Id));
        }, cancellationToken);
    }

    /// <summary>Changes the name, the e-mail and the level.</summary>
    public async Task<Result<PlatformAccountView>> UpdateAsync(int id, PlatformAccountInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var invalid = new ValidationErrors();
        var wanted = AssignableLevel(input.Level, required: false, invalid);
        if (invalid.Any)
        {
            return Result<PlatformAccountView>.Invalid(invalid);
        }

        return await ChangeAsync(id, actorId, async (change, ct) =>
        {
            var (user, current, actorIsOwner) = change;
            var level = wanted ?? current;
            if (level != current && level == PlatformLevels.Full && !actorIsOwner)
            {
                return Result<PlatformAccountView>.Conflict("level", ErrorCodes.NotOwner);
            }

            // Platform accounts sign in with their e-mail; a phone number, if one was ever set, stays.
            var profile = await accounts.UpdateProfileAsync(user, input.FullName, input.Email, user.PhoneNumber, ct);
            var errors = new ValidationErrors();
            foreach (var (field, code) in profile.Errors.Select(AccountErrors.ToField).Distinct())
            {
                errors.Add(field, code);
            }

            if (errors.Any)
            {
                return Result<PlatformAccountView>.Invalid(errors);
            }

            string[] changed =
            [
                .. profile.Changed,
                .. level != current ? ["level"] : Array.Empty<string>(),
            ];
            if (changed.Length == 0)
            {
                return null;
            }

            Check(await users.UpdateAsync(user));
            if (level != current)
            {
                await SetLevelAsync(user, current, level);
            }

            var levelChanged = level != current;
            await audit.RecordNowAsync(AuditActions.AccountUpdated, "user", user.Id, new
            {
                user.FullName,
                Changed = changed,
                From = levelChanged ? current : null,
                To = levelChanged ? level : null,
            }, ct);
            return null;
        }, cancellationToken);
    }

    /// <summary>Replaces a forgotten password with a temporary one (<see cref="UserAccountService.ResetPasswordAsync"/>).</summary>
    public async Task<Result<TemporaryPassword>> ResetPasswordAsync(int id, int actorId, CancellationToken cancellationToken = default)
    {
        TemporaryPassword? temporary = null;
        var result = await ChangeAsync(id, actorId, async (change, ct) =>
        {
            var user = change.User;
            temporary = await accounts.ResetPasswordAsync(user);
            await audit.RecordNowAsync(AuditActions.AccountPasswordSet, "user", user.Id, new { user.FullName }, ct);
            return null;
        }, cancellationToken);
        return result.Succeeded ? Result<TemporaryPassword>.Ok(temporary!) : result.As<TemporaryPassword>();
    }

    public async Task<Result<PlatformAccountView>> SetActiveAsync(
        int id, PlatformAccountActiveInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Active is not { } active)
        {
            return Result<PlatformAccountView>.Invalid("active", ErrorCodes.Required);
        }

        return await ChangeAsync(id, actorId, async (change, ct) =>
        {
            var user = change.User;
            if (user.IsActive == active)
            {
                return null;
            }

            user.IsActive = active;
            Check(await users.UpdateAsync(user));
            Check(await users.UpdateSecurityStampAsync(user));
            await audit.RecordNowAsync(
                active ? AuditActions.AccountReactivated : AuditActions.AccountDeactivated, "user", user.Id, new { user.FullName }, ct);
            return null;
        }, cancellationToken);
    }

    /// <summary>Deletes an account; the answer is the account as it was.</summary>
    public async Task<Result<PlatformAccountView>> DeleteAsync(int id, int actorId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await ChangeAsync(id, actorId, async (change, ct) =>
            {
                var (user, level, _) = change;
                var view = new PlatformAccountView(user.Id, user.FullName, user.Email, level, user.IsActive, user.CreatedAtUtc);
                Check(await users.DeleteAsync(user));
                await audit.RecordNowAsync(AuditActions.AccountRemoved, "user", id, new { user.FullName, Level = level }, ct);
                return Result<PlatformAccountView>.Ok(view);
            }, cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsReferenceViolation(exception))
        {
            return Result<PlatformAccountView>.Conflict("id", ErrorCodes.HasRecords);
        }
    }

    /// <summary>
    /// Loads a platform account (not the actor's) under the platform's lock and applies a change;
    /// null from the change means done (the account is read again), anything else is the answer.
    /// The actor must still have full access, and may change that account at all (see the class).
    /// </summary>
    private Task<Result<PlatformAccountView>> ChangeAsync(
        int id, int actorId, Func<Change, CancellationToken, Task<Result<PlatformAccountView>?>> change, CancellationToken cancellationToken) =>
        locks.RunPlatformAsync(CentreLocks.PlatformAccounts, "id", async ct =>
        {
            if (await ActorAsync(actorId, ct) is not { } actor)
            {
                return Result<PlatformAccountView>.Conflict("id", ErrorCodes.NotFullAdmin);
            }

            var user = await users.Users.FirstOrDefaultAsync(u => u.Id == id && u.CentreId == null, ct);
            if (user is null)
            {
                return Result<PlatformAccountView>.NotFound();
            }

            if (user.Id == actor.Id)
            {
                return Result<PlatformAccountView>.Conflict("id", ErrorCodes.Self);
            }

            var level = PlatformLevels.Of(user.ManagerLevel, await users.GetRolesAsync(user));
            if (level == PlatformLevels.Owner)
            {
                return Result<PlatformAccountView>.Conflict("id", ErrorCodes.IsOwner);
            }

            var actorIsOwner = actor.ManagerLevel == ManagerLevel.Owner;
            if (level == PlatformLevels.Full && !actorIsOwner)
            {
                return Result<PlatformAccountView>.Conflict("id", ErrorCodes.NotOwner);
            }

            if (await change(new Change(user, level, actorIsOwner), ct) is { } answer)
            {
                return answer;
            }

            var view = (await ListAsync(ct)).Single(a => a.Id == id);
            return Result<PlatformAccountView>.Ok(view);
        }, cancellationToken);

    /// <summary>
    /// The signed-in account if it still has full access to the platform (checked under the
    /// platform's lock): active, a super admin and not a viewer. Otherwise null.
    /// </summary>
    private async Task<ApplicationUser?> ActorAsync(int actorId, CancellationToken cancellationToken)
    {
        var actor = await users.Users.FirstOrDefaultAsync(u => u.Id == actorId && u.CentreId == null && u.IsActive, cancellationToken);
        if (actor is null)
        {
            return null;
        }

        var level = PlatformLevels.Of(actor.ManagerLevel, await users.GetRolesAsync(actor));
        return level is PlatformLevels.Owner or PlatformLevels.Full ? actor : null;
    }

    /// <summary>Swaps the role of one level for another's; the person's sessions end (new security stamp).</summary>
    private async Task SetLevelAsync(ApplicationUser user, string from, string to)
    {
        if (PlatformLevels.ExtraRole(from) is { } old)
        {
            Check(await users.RemoveFromRoleAsync(user, old));
        }

        if (PlatformLevels.ExtraRole(to) is { } added)
        {
            Check(await users.AddToRoleAsync(user, added));
        }

        Check(await users.UpdateSecurityStampAsync(user));
    }

    private static string? AssignableLevel(string? value, bool required, ValidationErrors errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (required)
            {
                errors.Add("level", ErrorCodes.Required);
            }

            return null;
        }

        var level = PlatformLevels.Assignable.FirstOrDefault(l => string.Equals(l, value.Trim(), StringComparison.Ordinal));
        if (level is null)
        {
            errors.Add("level", ErrorCodes.OutOfRange);
        }

        return level;
    }

    private static int Rank(string level) => level switch
    {
        PlatformLevels.Owner => 0,
        PlatformLevels.Full => 1,
        PlatformLevels.Centres => 2,
        _ => 3,
    };

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Identity refused a platform account change: " + string.Join(", ", result.Errors.Select(e => e.Code)));
        }
    }
}
