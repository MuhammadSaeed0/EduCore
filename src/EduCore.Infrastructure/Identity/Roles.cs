namespace EduCore.Infrastructure.Identity;

/// <summary>Global role names. Seeded by migration with fixed ids.</summary>
public static class Roles
{
    /// <summary>Every platform account has it: it opens the platform site and its centres.</summary>
    public const string PlatformAdmin = "PlatformAdmin";

    /// <summary>
    /// Given on top of <see cref="PlatformAdmin"/>: full access, so the platform's own settings (its
    /// look, the backup) and its accounts too. Platform admins without it are operators: they manage
    /// centres but see those settings disabled. The platform's owner (<see cref="ManagerLevel.Owner"/>
    /// with no centre) is one of them.
    /// </summary>
    public const string PlatformSuperAdmin = "PlatformSuperAdmin";

    /// <summary>
    /// Given on top of <see cref="PlatformAdmin"/>: sees everything an operator sees and changes
    /// nothing. Every request that would change something is refused for it on the server.
    /// </summary>
    public const string PlatformViewer = "PlatformViewer";
    public const string Manager = "Manager";
    public const string Employee = "Employee";

    /// <summary>
    /// A teacher's own account, linked to one teacher of the centre (<see cref="ApplicationUser.TeacherId"/>).
    /// Not staff: none of the staff endpoints accept it; it reaches the teacher's own groups through /api/teacher.
    /// </summary>
    public const string Teacher = "Teacher";

    /// <summary>Any centre staff member, for [Authorize(Roles = ...)].</summary>
    public const string Staff = Manager + "," + Employee;

    /// <summary>Centre staff and teachers' own accounts (endpoints both may read, such as the centre's features).</summary>
    public const string StaffOrTeacher = Staff + "," + Teacher;

    /// <summary>Roles that can be given to centre staff.</summary>
    public static readonly IReadOnlyList<string> CentreRoles = [Manager, Employee];

    internal static readonly (int Id, string Name)[] Seed =
    [
        (1, PlatformAdmin),
        (2, Manager),
        (3, Employee),
        (4, PlatformSuperAdmin),
        (5, Teacher),
        (6, PlatformViewer),
    ];
}

/// <summary>Custom claim types issued in the sign-in cookie.</summary>
public static class EduCoreClaims
{
    /// <summary>The centre the user belongs to. Absent for platform administrators.</summary>
    public const string CentreId = "educore:centre_id";

    public const string FullName = "educore:full_name";

    /// <summary>Present while the person must choose their own password before anything else.</summary>
    public const string MustChangePassword = "educore:must_change_password";
}
