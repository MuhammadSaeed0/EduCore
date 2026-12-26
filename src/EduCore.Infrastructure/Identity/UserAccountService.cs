using System.Net.Mail;
using EduCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Identity;

/// <param name="MustChangePassword">The password was chosen by someone else, so the person replaces it at first sign-in.</param>
public sealed record NewUser(
    string FullName, string? Email, string? Phone, string Password, string Role, bool MustChangePassword = false);

public sealed record AccountResult(bool Succeeded, ApplicationUser? User, IReadOnlyList<string> Errors)
{
    public static AccountResult Fail(params string[] errors) => new(false, null, errors);
}

/// <summary>The error codes, or, when there are none, the names of the details that changed.</summary>
public sealed record ProfileChange(IReadOnlyList<string> Errors, IReadOnlyList<string> Changed);

/// <summary>
/// Creates users and finds them for sign-in. Every lookup is scoped to one centre
/// (or to platform administrators when the centre is null).
/// </summary>
public sealed class UserAccountService(UserManager<ApplicationUser> users, EduCoreDbContext db)
{
    /// <summary>A centre's staff account. The centre's first manager becomes its owner.</summary>
    public async Task<AccountResult> CreateCentreUserAsync(int centreId, NewUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!Roles.CentreRoles.Contains(user.Role))
        {
            return AccountResult.Fail("invalid_role");
        }

        var owner = user.Role == Roles.Manager && !await db.Users
            .AnyAsync(u => u.CentreId == centreId && u.ManagerLevel == ManagerLevel.Owner, cancellationToken);
        return await CreateAsync(centreId, user, cancellationToken, u =>
        {
            if (owner)
            {
                u.ManagerLevel = ManagerLevel.Owner;
            }
        });
    }

    /// <summary>A teacher's own account (role <see cref="Roles.Teacher"/>), linked to the centre's teacher.</summary>
    public Task<AccountResult> CreateTeacherUserAsync(
        int centreId, int teacherId, NewUser user, bool showStudentPhones, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Role == Roles.Teacher
            ? CreateAsync(centreId, user, cancellationToken, u =>
            {
                u.TeacherId = teacherId;
                u.Permissions = StaffRights.None;
                u.ShowStudentPhones = showStudentPhones;
            })
            : Task.FromResult(AccountResult.Fail("invalid_role"));
    }

    public Task<AccountResult> CreatePlatformAdminAsync(NewUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        return user.Role == Roles.PlatformAdmin
            ? CreateAsync(null, user, cancellationToken)
            : Task.FromResult(AccountResult.Fail("invalid_role"));
    }

    /// <summary>Makes a platform admin a super admin (see <see cref="Roles.PlatformSuperAdmin"/>).</summary>
    public async Task<bool> MakePlatformSuperAdminAsync(ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.IsPlatformAdmin)
        {
            return false;
        }

        return await users.IsInRoleAsync(user, Roles.PlatformSuperAdmin)
            || (await users.AddToRoleAsync(user, Roles.PlatformSuperAdmin)).Succeeded;
    }

    /// <summary>
    /// Makes a platform super admin the platform's owner (<see cref="PlatformLevels.Owner"/>) when the
    /// platform has none yet. False when the account is not a super admin or another one owns the platform.
    /// </summary>
    public async Task<bool> MakePlatformOwnerAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (!user.IsPlatformAdmin || !await users.IsInRoleAsync(user, Roles.PlatformSuperAdmin))
        {
            return false;
        }

        if (user.ManagerLevel == ManagerLevel.Owner)
        {
            return true;
        }

        if (await db.Users.AnyAsync(u => u.CentreId == null && u.ManagerLevel == ManagerLevel.Owner, cancellationToken))
        {
            return false;
        }

        user.ManagerLevel = ManagerLevel.Owner;
        return (await users.UpdateAsync(user)).Succeeded;
    }

    /// <summary>
    /// Finds the user who may sign in with <paramref name="login"/> (an e-mail or a phone number)
    /// within <paramref name="centreId"/>; null means platform administrators only.
    /// </summary>
    public async Task<ApplicationUser?> FindForLoginAsync(int? centreId, string login, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(login))
        {
            return null;
        }

        var query = db.Users.Where(u => u.CentreId == centreId);

        if (LoginIdentifier.IsEmail(login))
        {
            var email = users.NormalizeEmail(login.Trim());
            return await query.FirstOrDefaultAsync(u => u.NormalizedEmail == email, cancellationToken);
        }

        var phone = LoginIdentifier.NormalizePhone(login);
        return phone is null
            ? null
            : await query.FirstOrDefaultAsync(u => u.PhoneNumber == phone, cancellationToken);
    }

    /// <summary>
    /// Checks new details as for a new account and, when they are fine, puts them on the user
    /// (the caller saves).
    /// </summary>
    public async Task<ProfileChange> UpdateProfileAsync(
        ApplicationUser user, string? fullName, string? email, string? phone, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        var profile = await CheckAsync(user.CentreId, fullName, email, phone, user.Id, cancellationToken);
        if (profile.Errors.Count > 0)
        {
            return new ProfileChange(profile.Errors, []);
        }

        var changed = new List<string>();
        if (user.FullName != profile.FullName)
        {
            changed.Add("fullName");
        }

        if (user.Email != profile.Email)
        {
            changed.Add("email");
        }

        if (user.PhoneNumber != profile.Phone)
        {
            changed.Add("phone");
        }

        user.FullName = profile.FullName;
        user.Email = profile.Email;
        user.PhoneNumber = profile.Phone;
        return new ProfileChange([], changed);
    }

    public async Task<bool> IsPasswordAllowedAsync(ApplicationUser user, string password)
    {
        foreach (var validator in users.PasswordValidators)
        {
            if (!(await validator.ValidateAsync(users, user, password)).Succeeded)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Gives an account a new temporary password and returns it, for whoever reset the account to pass
    /// on. The person chooses their own at the next sign-in, a lock left by wrong passwords is lifted,
    /// and the security stamp changes, so their open sessions end. The caller audits it, without the password.
    /// </summary>
    public async Task<TemporaryPassword> ResetPasswordAsync(ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);
        var temporary = TemporaryPassword.Generate();
        user.MustChangePassword = true;
        user.LockoutEnd = null;
        user.AccessFailedCount = 0;
        foreach (var result in new[] { await users.RemovePasswordAsync(user), await users.AddPasswordAsync(user, temporary.Password) })
        {
            if (!result.Succeeded)
            {
                throw new InvalidOperationException("Identity refused a password: " + string.Join(", ", result.Errors.Select(e => e.Code)));
            }
        }

        return temporary;
    }

    private sealed record Profile(string FullName, string? Email, string? Phone, List<string> Errors);

    /// <summary>Tidies and checks an account's details; <paramref name="exceptId"/> is the account being edited.</summary>
    private async Task<Profile> CheckAsync(
        int? centreId, string? newName, string? newEmail, string? newPhone, int? exceptId, CancellationToken cancellationToken)
    {
        var fullName = newName?.Trim() ?? "";
        var email = string.IsNullOrWhiteSpace(newEmail) ? null : newEmail.Trim();
        var phone = string.IsNullOrWhiteSpace(newPhone) ? null : LoginIdentifier.NormalizePhone(newPhone);

        var errors = new List<string>();
        if (fullName.Length == 0 || fullName.Length > ApplicationUser.FullNameMaxLength)
        {
            errors.Add("invalid_full_name");
        }

        if (email is null && phone is null)
        {
            errors.Add(string.IsNullOrWhiteSpace(newPhone) ? "email_or_phone_required" : "invalid_phone");
        }

        if (!string.IsNullOrWhiteSpace(newPhone) && phone is null)
        {
            errors.Add("invalid_phone");
        }

        if (email is not null && (!MailAddress.TryCreate(email, out var parsed) || parsed.Address != email))
        {
            errors.Add("invalid_email");
        }

        if (centreId is null && email is null)
        {
            errors.Add("email_required");
        }

        if (errors.Count > 0)
        {
            return new Profile(fullName, email, phone, errors.Distinct().ToList());
        }

        if (email is not null && await FindForLoginAsync(centreId, email, cancellationToken) is { } emailOwner && emailOwner.Id != exceptId)
        {
            errors.Add("duplicate_email");
        }

        if (phone is not null && await FindForLoginAsync(centreId, phone, cancellationToken) is { } phoneOwner && phoneOwner.Id != exceptId)
        {
            errors.Add("duplicate_phone");
        }

        return new Profile(fullName, email, phone, errors);
    }

    private async Task<AccountResult> CreateAsync(
        int? centreId, NewUser input, CancellationToken cancellationToken, Action<ApplicationUser>? configure = null)
    {
        var profile = await CheckAsync(centreId, input.FullName, input.Email, input.Phone, exceptId: null, cancellationToken);
        if (profile.Errors.Count > 0)
        {
            return new AccountResult(false, null, profile.Errors);
        }

        var user = new ApplicationUser
        {
            UserName = $"u_{Guid.NewGuid():N}",
            CentreId = centreId,
            FullName = profile.FullName,
            Email = profile.Email,
            PhoneNumber = profile.Phone,
            IsActive = true,
            MustChangePassword = input.MustChangePassword,
        };
        configure?.Invoke(user);

        var created = await users.CreateAsync(user, input.Password);
        if (!created.Succeeded)
        {
            return new AccountResult(false, null, created.Errors.Select(e => e.Code).ToList());
        }

        var role = await users.AddToRoleAsync(user, input.Role);
        if (!role.Succeeded)
        {
            await users.DeleteAsync(user);
            return new AccountResult(false, null, role.Errors.Select(e => e.Code).ToList());
        }

        return new AccountResult(true, user, []);
    }
}
