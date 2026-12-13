using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Api.Controllers;

public sealed record UserListItem(int Id, string FullName, string? Email, string? Phone, IReadOnlyList<string> Roles, bool IsActive);

/// <summary>Staff accounts of the current centre. Managers only.</summary>
[ApiController]
[Route("api/users")]
[Authorize(Roles = Roles.Manager)]
public sealed class UsersController(EduCoreDbContext db, ITenantContext tenant) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<UserListItem>> List(CancellationToken cancellationToken)
    {
        var centreId = tenant.CentreId;

        var users = await db.Users.AsNoTracking()
            .Where(u => u.CentreId == centreId)
            .OrderBy(u => u.FullName)
            .Select(u => new
            {
                u.Id,
                u.FullName,
                u.Email,
                u.PhoneNumber,
                u.IsActive,
                Roles = db.UserRoles.Where(ur => ur.UserId == u.Id)
                    .Join(db.Roles, ur => ur.RoleId, r => r.Id, (_, r) => r.Name!)
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        return users.Select(u => new UserListItem(u.Id, u.FullName, u.Email, u.PhoneNumber, u.Roles, u.IsActive)).ToList();
    }
}
