using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Identity;

/// <summary>
/// What the signed-in person of this request may do, read from the database (once per request),
/// not from the sign-in cookie: a manager's change to someone's permissions or role counts from
/// that person's next request. Managers have every permission; an inactive account or one of
/// another centre has none.
/// </summary>
public sealed class StaffAccess(EduCoreDbContext db, ICurrentActor actor, ITenantContext tenant)
{
    private StaffRights? _granted;

    public async Task<StaffRights> GrantedAsync(CancellationToken cancellationToken = default)
    {
        if (_granted is { } known)
        {
            return known;
        }

        var granted = StaffRights.None;
        if (actor.Actor is { } current && tenant.IsResolved)
        {
            var centreId = tenant.CentreId;
            var row = await db.Users.AsNoTracking()
                .Where(u => u.Id == current.UserId && u.CentreId == centreId && u.IsActive && u.TeacherId == null)
                .Select(u => new
                {
                    u.Permissions,
                    IsManager = db.UserRoles.Any(ur => ur.UserId == u.Id &&
                        db.Roles.Any(r => r.Id == ur.RoleId && r.Name == Roles.Manager)),
                })
                .FirstOrDefaultAsync(cancellationToken);
            if (row is not null)
            {
                granted = row.IsManager ? StaffPermissions.Everything : row.Permissions & StaffPermissions.Everything;
            }
        }

        _granted = granted;
        return granted;
    }

    public async Task<bool> HasAsync(StaffRights permission, CancellationToken cancellationToken = default) =>
        (await GrantedAsync(cancellationToken)).HasFlag(permission);
}
