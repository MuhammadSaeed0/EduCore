using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Identity;

/// <param name="Members">How many accounts have the title.</param>
public sealed record StaffTitleView(int Id, string Name, IReadOnlyList<string> Permissions, int Members);

/// <summary>A job title's name and its whole set of permissions, as keys.</summary>
public sealed record StaffTitleEdit(string? Name, IReadOnlyList<string>? Permissions);

/// <summary>
/// The centre's job titles (an accountant, the front desk...) and what each may do. Any manager
/// runs them. Changing a title's permissions changes them for every employee who has it, at their
/// next request; removing a title leaves its employees the permissions they had, as their own.
/// </summary>
public sealed class StaffTitleService(EduCoreDbContext db, ITenantContext tenant, AuditLog audit, CentreLocks locks, TimeProvider time)
{
    public async Task<IReadOnlyList<StaffTitleView>> ListAsync(CancellationToken cancellationToken = default)
    {
        var centreId = tenant.CentreId;
        var rows = await db.StaffTitles.AsNoTracking()
            .OrderBy(t => t.Name)
            .Select(t => new
            {
                t.Id,
                t.Name,
                t.Permissions,
                Members = db.Users.Count(u => u.CentreId == centreId && u.TitleId == t.Id),
            })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(t => new StaffTitleView(t.Id, t.Name, StaffPermissions.Keys(t.Permissions), t.Members))];
    }

    public async Task<Result<StaffTitleView>> AddAsync(StaffTitleEdit input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (name, permissions, errors) = Read(input);
        if (errors.Any)
        {
            return Result<StaffTitleView>.Invalid(errors);
        }

        return await locks.RunAsync(CentreLocks.Staff, exclusive: true, "name", async ct =>
        {
            if (await db.StaffTitles.AnyAsync(t => t.Name == name, ct))
            {
                return Result<StaffTitleView>.Invalid("name", ErrorCodes.Duplicate);
            }

            var title = new StaffTitle { Name = name, Permissions = permissions, CreatedAtUtc = time.GetUtcNow().UtcDateTime };
            db.StaffTitles.Add(title);
            await db.SaveChangesAsync(ct);
            await audit.RecordNowAsync(
                AuditActions.StaffTitleAdded, "staff_title", title.Id, new { title.Name, Permissions = StaffPermissions.Keys(permissions) }, ct);
            return Result<StaffTitleView>.Ok(new StaffTitleView(title.Id, title.Name, StaffPermissions.Keys(permissions), 0));
        }, cancellationToken);
    }

    public async Task<Result<StaffTitleView>> UpdateAsync(int id, StaffTitleEdit input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (name, permissions, errors) = Read(input);
        if (errors.Any)
        {
            return Result<StaffTitleView>.Invalid(errors);
        }

        return await locks.RunAsync(CentreLocks.Staff, exclusive: true, "name", async ct =>
        {
            var title = await db.StaffTitles.FirstOrDefaultAsync(t => t.Id == id, ct);
            if (title is null)
            {
                return Result<StaffTitleView>.NotFound();
            }

            if (await db.StaffTitles.AnyAsync(t => t.Id != id && t.Name == name, ct))
            {
                return Result<StaffTitleView>.Invalid("name", ErrorCodes.Duplicate);
            }

            var before = title.Permissions;
            var renamed = title.Name != name;
            title.Name = name;
            title.Permissions = permissions;
            var centreId = tenant.CentreId;
            var members = await db.Users.Where(u => u.CentreId == centreId && u.TitleId == id).ToListAsync(ct);
            foreach (var member in members)
            {
                member.Permissions = permissions;
            }

            if (renamed || before != permissions)
            {
                audit.Record(AuditActions.StaffTitleUpdated, "staff_title", title.Id, new
                {
                    title.Name,
                    Added = StaffPermissions.Keys(permissions & ~before),
                    Removed = StaffPermissions.Keys(before & ~permissions),
                    Members = members.Count,
                });
            }

            await db.SaveChangesAsync(ct);
            return Result<StaffTitleView>.Ok(new StaffTitleView(title.Id, title.Name, StaffPermissions.Keys(permissions), members.Count));
        }, cancellationToken);
    }

    public Task<Result<StaffTitleView>> DeleteAsync(int id, CancellationToken cancellationToken = default) =>
        locks.RunAsync(CentreLocks.Staff, exclusive: true, "id", async ct =>
        {
            var title = await db.StaffTitles.FirstOrDefaultAsync(t => t.Id == id, ct);
            if (title is null)
            {
                return Result<StaffTitleView>.NotFound();
            }

            var centreId = tenant.CentreId;
            var members = await db.Users.Where(u => u.CentreId == centreId && u.TitleId == id).ToListAsync(ct);
            foreach (var member in members)
            {
                member.TitleId = null;
            }

            await db.SaveChangesAsync(ct);
            db.StaffTitles.Remove(title);
            audit.Record(AuditActions.StaffTitleRemoved, "staff_title", id, new { title.Name, Members = members.Count });
            await db.SaveChangesAsync(ct);
            return Result<StaffTitleView>.Ok(new StaffTitleView(id, title.Name, StaffPermissions.Keys(title.Permissions), 0));
        }, cancellationToken);

    private static (string Name, StaffRights Permissions, ValidationErrors Errors) Read(StaffTitleEdit input)
    {
        var errors = new ValidationErrors();
        var name = Input.RequiredText(input.Name, StaffTitle.NameMaxLength, "name", errors);
        var permissions = StaffRights.None;
        if (input.Permissions is not { } keys)
        {
            errors.Add("permissions", ErrorCodes.Required);
        }
        else
        {
            foreach (var key in keys)
            {
                if (StaffPermissions.FromKey(key) is { } permission)
                {
                    permissions |= permission;
                }
                else
                {
                    errors.Add("permissions", ErrorCodes.OutOfRange);
                    break;
                }
            }
        }

        return (name, permissions, errors);
    }
}
