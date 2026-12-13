using EduCore.Domain.Common;

namespace EduCore.Domain.Academics;

/// <summary>A school year (e.g. "الصف الأول الثانوي"). Each centre keeps its own list.</summary>
public class Grade : ITenantEntity
{
    public const int NameMaxLength = 100;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public string Name { get; set; } = "";

    /// <summary>Display order in lists (lower first).</summary>
    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; }
}
