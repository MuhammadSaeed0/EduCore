using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace EduCore.Infrastructure.Identity;

/// <summary>Adds the user's centre and display name to the sign-in cookie.</summary>
internal sealed class EduCoreClaimsPrincipalFactory(
    UserManager<ApplicationUser> userManager,
    RoleManager<IdentityRole<int>> roleManager,
    IOptions<IdentityOptions> options)
    : UserClaimsPrincipalFactory<ApplicationUser, IdentityRole<int>>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (user.CentreId is { } centreId)
        {
            identity.AddClaim(new Claim(EduCoreClaims.CentreId, centreId.ToString(CultureInfo.InvariantCulture)));
        }

        identity.AddClaim(new Claim(EduCoreClaims.FullName, user.FullName));
        return identity;
    }
}
