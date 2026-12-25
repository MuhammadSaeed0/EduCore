namespace EduCore.Infrastructure.Identity;

/// <summary>
/// What a platform account may do, as one key. Read from its roles and its owner mark; given and
/// changed on the platform's accounts page (<see cref="PlatformAccountService"/>).
/// </summary>
public static class PlatformLevels
{
    /// <summary>
    /// The platform's owner (its first account, <see cref="ManagerLevel.Owner"/> with no centre): full
    /// access, and the only one who gives or changes full access. Nobody changes the owner.
    /// </summary>
    public const string Owner = "owner";

    /// <summary>Everything (<see cref="Roles.PlatformSuperAdmin"/>): centres, billing, the platform's settings and its accounts.</summary>
    public const string Full = "full";

    /// <summary>Centres and billing (an operator); the platform's settings and accounts are closed to it.</summary>
    public const string Centres = "centres";

    /// <summary>Sees what an operator sees and changes nothing (<see cref="Roles.PlatformViewer"/>).</summary>
    public const string Viewer = "viewer";

    /// <summary>The levels an account can be given. The owner is not given: it is the platform's first account.</summary>
    public static IReadOnlyList<string> Assignable { get; } = [Full, Centres, Viewer];

    /// <summary>The level of a platform account with these roles. A viewer's role wins over the others.</summary>
    public static string Of(ManagerLevel managerLevel, ICollection<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        if (roles.Contains(Roles.PlatformViewer))
        {
            return Viewer;
        }

        if (roles.Contains(Roles.PlatformSuperAdmin))
        {
            return managerLevel == ManagerLevel.Owner ? Owner : Full;
        }

        return Centres;
    }

    /// <summary>The role a level adds on top of <see cref="Roles.PlatformAdmin"/>; null for an operator.</summary>
    internal static string? ExtraRole(string level) => level switch
    {
        Full => Roles.PlatformSuperAdmin,
        Viewer => Roles.PlatformViewer,
        _ => null,
    };
}
