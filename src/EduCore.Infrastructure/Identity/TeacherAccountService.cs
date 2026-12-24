using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Identity;

/// <summary>A teacher's sign-in account as the manager sees it; <see cref="Exists"/> is false before one is made.</summary>
public sealed record TeacherAccountView(
    int TeacherId, bool Exists, string? Email, string? Phone, bool IsActive, bool ShowStudentPhones);

public sealed record TeacherAccountInput(string? Email, string? Phone, string? Password, bool? ShowStudentPhones);

public sealed record TeacherPhonesInput(bool? ShowStudentPhones);

/// <summary>
/// Managers make and run teachers' own accounts from the teacher's page: one account per teacher,
/// named after the teacher, with the same password rules as staff accounts. Each change runs under
/// the centre's staff lock, checks the actor is still an active manager and is audited.
/// Turning an account off (or archiving the teacher) ends its access from the next request.
/// </summary>
public sealed class TeacherAccountService(
    UserManager<ApplicationUser> users,
    UserAccountService accounts,
    EduCoreDbContext db,
    ITenantContext tenant,
    AuditLog audit,
    CentreLocks locks)
{
    public async Task<Result<TeacherAccountView>> GetAsync(int teacherId, CancellationToken cancellationToken = default)
    {
        if (!await db.Teachers.AnyAsync(t => t.Id == teacherId, cancellationToken))
        {
            return Result<TeacherAccountView>.NotFound();
        }

        return Result<TeacherAccountView>.Ok(await ViewAsync(teacherId, cancellationToken));
    }

    public async Task<Result<TeacherAccountView>> CreateAsync(
        int teacherId, TeacherAccountInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrEmpty(input.Password))
        {
            return Result<TeacherAccountView>.Invalid("password", ErrorCodes.Required);
        }

        return await locks.RunAsync(CentreLocks.Staff, exclusive: true, "id", async ct =>
        {
            if (!await IsActiveManagerAsync(actorId, ct))
            {
                return Result<TeacherAccountView>.Conflict("id", ErrorCodes.NotManager);
            }

            var teacher = await db.Teachers.AsNoTracking()
                .Where(t => t.Id == teacherId)
                .Select(t => new { t.FullName, t.IsActive })
                .FirstOrDefaultAsync(ct);
            if (teacher is null)
            {
                return Result<TeacherAccountView>.NotFound();
            }

            if (!teacher.IsActive)
            {
                return Result<TeacherAccountView>.Conflict("id", ErrorCodes.Archived);
            }

            if (await FindAsync(teacherId, ct) is not null)
            {
                return Result<TeacherAccountView>.Conflict("id", ErrorCodes.Duplicate);
            }

            var result = await accounts.CreateTeacherUserAsync(
                tenant.CentreId,
                teacherId,
                new NewUser(teacher.FullName, input.Email, input.Phone, input.Password!, Roles.Teacher),
                input.ShowStudentPhones ?? false,
                ct);
            if (!result.Succeeded)
            {
                var errors = new ValidationErrors();
                foreach (var (field, code) in result.Errors.Select(AccountErrors.ToField).Distinct())
                {
                    errors.Add(field, code);
                }

                return Result<TeacherAccountView>.Invalid(errors);
            }

            var user = result.User!;
            await audit.RecordNowAsync(AuditActions.TeacherAccountAdded, "teacher", teacherId, new { user.FullName }, ct);
            return Result<TeacherAccountView>.Ok(await ViewAsync(teacherId, ct));
        }, cancellationToken);
    }

    public async Task<Result<TeacherAccountView>> SetActiveAsync(
        int teacherId, StaffActiveInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Active is not { } active)
        {
            return Result<TeacherAccountView>.Invalid("active", ErrorCodes.Required);
        }

        return await ChangeAsync(teacherId, actorId, async (user, ct) =>
        {
            if (user.IsActive == active)
            {
                return null;
            }

            if (active && !await db.Teachers.AnyAsync(t => t.Id == teacherId && t.IsActive, ct))
            {
                return Result<TeacherAccountView>.Conflict("id", ErrorCodes.Archived);
            }

            user.IsActive = active;
            Check(await users.UpdateAsync(user));
            Check(await users.UpdateSecurityStampAsync(user));
            await audit.RecordNowAsync(
                active ? AuditActions.TeacherAccountReactivated : AuditActions.TeacherAccountDeactivated,
                "teacher", teacherId, new { user.FullName }, ct);
            return null;
        }, cancellationToken);
    }

    public async Task<Result<TeacherAccountView>> SetPasswordAsync(
        int teacherId, StaffPasswordInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (string.IsNullOrEmpty(input.Password))
        {
            return Result<TeacherAccountView>.Invalid("password", ErrorCodes.Required);
        }

        return await ChangeAsync(teacherId, actorId, async (user, ct) =>
        {
            if (!await accounts.IsPasswordAllowedAsync(user, input.Password))
            {
                return Result<TeacherAccountView>.Invalid("password", ErrorCodes.WeakPassword);
            }

            await accounts.ReplacePasswordAsync(user, input.Password);
            await audit.RecordNowAsync(AuditActions.TeacherAccountPasswordSet, "teacher", teacherId, new { user.FullName }, ct);
            return null;
        }, cancellationToken);
    }

    /// <summary>Whether the teacher sees their students' phone numbers. Counts from the teacher's next request.</summary>
    public async Task<Result<TeacherAccountView>> SetPhonesAsync(
        int teacherId, TeacherPhonesInput input, int actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.ShowStudentPhones is not { } show)
        {
            return Result<TeacherAccountView>.Invalid("showStudentPhones", ErrorCodes.Required);
        }

        return await ChangeAsync(teacherId, actorId, async (user, ct) =>
        {
            if (user.ShowStudentPhones == show)
            {
                return null;
            }

            user.ShowStudentPhones = show;
            Check(await users.UpdateAsync(user));
            await audit.RecordNowAsync(
                AuditActions.TeacherAccountPhonesSet, "teacher", teacherId, new { user.FullName, ShowStudentPhones = show }, ct);
            return null;
        }, cancellationToken);
    }

    public async Task<Result<TeacherAccountView>> DeleteAsync(int teacherId, int actorId, CancellationToken cancellationToken = default)
    {
        try
        {
            return await ChangeAsync(teacherId, actorId, async (user, ct) =>
            {
                Check(await users.DeleteAsync(user));
                await audit.RecordNowAsync(AuditActions.TeacherAccountRemoved, "teacher", teacherId, new { user.FullName }, ct);
                return null;
            }, cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsReferenceViolation(exception))
        {
            return Result<TeacherAccountView>.Conflict("id", ErrorCodes.HasRecords);
        }
    }

    /// <summary>
    /// Turns the teacher's account off when the teacher is archived: their access ends at once.
    /// The caller saves (the account change is saved through the user manager here).
    /// </summary>
    public async Task DeactivateForArchivedTeacherAsync(int teacherId, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(teacherId, cancellationToken) is { IsActive: true } user)
        {
            user.IsActive = false;
            Check(await users.UpdateAsync(user));
            Check(await users.UpdateSecurityStampAsync(user));
            await audit.RecordNowAsync(AuditActions.TeacherAccountDeactivated, "teacher", teacherId, new { user.FullName }, cancellationToken);
        }
    }

    private Task<Result<TeacherAccountView>> ChangeAsync(
        int teacherId,
        int actorId,
        Func<ApplicationUser, CancellationToken, Task<Result<TeacherAccountView>?>> change,
        CancellationToken cancellationToken) =>
        locks.RunAsync(CentreLocks.Staff, exclusive: true, "id", async ct =>
        {
            if (!await IsActiveManagerAsync(actorId, ct))
            {
                return Result<TeacherAccountView>.Conflict("id", ErrorCodes.NotManager);
            }

            if (!await db.Teachers.AnyAsync(t => t.Id == teacherId, ct) || await FindAsync(teacherId, ct) is not { } user)
            {
                return Result<TeacherAccountView>.NotFound();
            }

            return await change(user, ct) ?? Result<TeacherAccountView>.Ok(await ViewAsync(teacherId, ct));
        }, cancellationToken);

    private Task<ApplicationUser?> FindAsync(int teacherId, CancellationToken cancellationToken)
    {
        var centreId = tenant.CentreId;
        return users.Users.FirstOrDefaultAsync(u => u.CentreId == centreId && u.TeacherId == teacherId, cancellationToken);
    }

    private async Task<TeacherAccountView> ViewAsync(int teacherId, CancellationToken cancellationToken)
    {
        var centreId = tenant.CentreId;
        var user = await db.Users.AsNoTracking()
            .Where(u => u.CentreId == centreId && u.TeacherId == teacherId)
            .Select(u => new { u.Email, u.PhoneNumber, u.IsActive, u.ShowStudentPhones })
            .FirstOrDefaultAsync(cancellationToken);
        return user is null
            ? new TeacherAccountView(teacherId, false, null, null, false, false)
            : new TeacherAccountView(teacherId, true, user.Email, user.PhoneNumber, user.IsActive, user.ShowStudentPhones);
    }

    private async Task<bool> IsActiveManagerAsync(int actorId, CancellationToken cancellationToken)
    {
        var centreId = tenant.CentreId;
        var actor = await users.Users.FirstOrDefaultAsync(u => u.Id == actorId && u.CentreId == centreId && u.IsActive, cancellationToken);
        return actor is not null && await users.IsInRoleAsync(actor, Roles.Manager);
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Identity refused a teacher account change: " + string.Join(", ", result.Errors.Select(e => e.Code)));
        }
    }
}
