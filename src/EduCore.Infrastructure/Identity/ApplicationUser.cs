using EduCore.Domain.Centres;
using Microsoft.AspNetCore.Identity;

namespace EduCore.Infrastructure.Identity;

/// <summary>
/// A person who signs in. Centre staff belong to exactly one centre (<see cref="CentreId"/>);
/// platform administrators have no centre.
/// <para>
/// Sign-in uses the e-mail or the phone number, unique per centre. <c>UserName</c> is an internal,
/// generated, globally unique value and is never shown or used to sign in.
/// </para>
/// </summary>
public class ApplicationUser : IdentityUser<int>
{
    public const int FullNameMaxLength = 150;

    /// <summary>The owning centre, or null for a platform administrator.</summary>
    public int? CentreId { get; set; }

    public Centre? Centre { get; set; }

    public string FullName { get; set; } = "";

    /// <summary>Inactive users cannot sign in; existing sessions end at the next security-stamp check.</summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>What an employee may do (managers have everything whatever this holds).</summary>
    public StaffRights Permissions { get; set; } = StaffPermissions.FrontDesk;

    /// <summary>
    /// For a manager: an ordinary manager, a master manager, or the centre's owner (its first
    /// manager). Only masters add or change managers; nobody changes the owner. Ordinary for everyone else.
    /// </summary>
    public ManagerLevel ManagerLevel { get; set; }

    /// <summary>
    /// For an employee: the job title whose permissions they have (<see cref="Permissions"/> holds a
    /// copy, kept in step when the title changes). Null when the employee's permissions are their own.
    /// </summary>
    public int? TitleId { get; set; }

    /// <summary>
    /// For a teacher's account (role <see cref="Roles.Teacher"/>): the centre's teacher it belongs to.
    /// Null for staff and platform administrators. One account per teacher.
    /// </summary>
    public int? TeacherId { get; set; }

    /// <summary>For a teacher's account: whether the manager lets the teacher see students' phone numbers.</summary>
    public bool ShowStudentPhones { get; set; }

    /// <summary>
    /// The password was given to this person by someone else (a new account, or a reset): they may do
    /// nothing but choose their own (see <see cref="EduCoreClaims.MustChangePassword"/>).
    /// </summary>
    public bool MustChangePassword { get; set; }

    public bool IsPlatformAdmin => CentreId is null;

    public bool IsTeacherAccount => TeacherId is not null;
}
