namespace EduCore.Infrastructure.Identity;

/// <summary>Global role names. Seeded by migration with fixed ids.</summary>
public static class Roles
{
    public const string PlatformAdmin = "PlatformAdmin";

    /// <summary>
    /// Given on top of <see cref="PlatformAdmin"/>: may change the platform's own settings (its look).
    /// Platform admins without it are operators: they manage centres but see those settings disabled.
    /// </summary>
    public const string PlatformSuperAdmin = "PlatformSuperAdmin";
    public const string Manager = "Manager";
    public const string Employee = "Employee";

    /// <summary>Any centre staff member, for [Authorize(Roles = ...)].</summary>
    public const string Staff = Manager + "," + Employee;

    /// <summary>Roles that can be given to centre staff.</summary>
    public static readonly IReadOnlyList<string> CentreRoles = [Manager, Employee];

    internal static readonly (int Id, string Name)[] Seed =
    [
        (1, PlatformAdmin),
        (2, Manager),
        (3, Employee),
        (4, PlatformSuperAdmin),
    ];
}

/// <summary>Custom claim types issued in the sign-in cookie.</summary>
public static class EduCoreClaims
{
    /// <summary>The centre the user belongs to. Absent for platform administrators.</summary>
    public const string CentreId = "educore:centre_id";

    public const string FullName = "educore:full_name";
}
