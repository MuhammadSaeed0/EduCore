using System.Net.Mail;
using EduCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Identity;

public sealed record NewUser(string FullName, string? Email, string? Phone, string Password, string Role);

public sealed record AccountResult(bool Succeeded, ApplicationUser? User, IReadOnlyList<string> Errors)
{
    public static AccountResult Fail(params string[] errors) => new(false, null, errors);
}

/// <summary>
/// Creates users and finds them for sign-in. Every lookup is scoped to one centre
/// (or to platform administrators when the centre is null).
/// </summary>
public sealed class UserAccountService(UserManager<ApplicationUser> users, EduCoreDbContext db)
{
    public Task<AccountResult> CreateCentreUserAsync(int centreId, NewUser user, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        return Roles.CentreRoles.Contains(user.Role)
            ? CreateAsync(centreId, user, cancellationToken)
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

    private async Task<AccountResult> CreateAsync(int? centreId, NewUser input, CancellationToken cancellationToken)
    {
        var fullName = input.FullName?.Trim() ?? "";
        var email = string.IsNullOrWhiteSpace(input.Email) ? null : input.Email.Trim();
        var phone = string.IsNullOrWhiteSpace(input.Phone) ? null : LoginIdentifier.NormalizePhone(input.Phone);

        var errors = new List<string>();
        if (fullName.Length == 0 || fullName.Length > ApplicationUser.FullNameMaxLength)
        {
            errors.Add("invalid_full_name");
        }

        if (email is null && phone is null)
        {
            errors.Add(string.IsNullOrWhiteSpace(input.Phone) ? "email_or_phone_required" : "invalid_phone");
        }

        if (!string.IsNullOrWhiteSpace(input.Phone) && phone is null)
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
            return new AccountResult(false, null, errors.Distinct().ToList());
        }

        if (email is not null && await FindForLoginAsync(centreId, email, cancellationToken) is not null)
        {
            errors.Add("duplicate_email");
        }

        if (phone is not null && await FindForLoginAsync(centreId, phone, cancellationToken) is not null)
        {
            errors.Add("duplicate_phone");
        }

        if (errors.Count > 0)
        {
            return new AccountResult(false, null, errors);
        }

        var user = new ApplicationUser
        {
            UserName = $"u_{Guid.NewGuid():N}",
            CentreId = centreId,
            FullName = fullName,
            Email = email,
            PhoneNumber = phone,
            IsActive = true,
        };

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
