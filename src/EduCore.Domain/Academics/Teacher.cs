using EduCore.Domain.Common;

namespace EduCore.Domain.Academics;

public class Teacher : ITenantEntity
{
    public const int FullNameMaxLength = 150;
    public const int PhoneMaxLength = 20;
    public const int NotesMaxLength = 1000;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public string FullName { get; set; } = "";

    /// <summary>Normalised digits only (see the phone rules used for sign-in).</summary>
    public string? Phone { get; set; }

    public string? Notes { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }
}
