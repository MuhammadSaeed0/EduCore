using EduCore.Domain.Common;

namespace EduCore.Domain.Academics;

/// <summary>A taught subject (e.g. "رياضيات"). Each centre keeps its own list.</summary>
public class Subject : ITenantEntity
{
    public const int NameMaxLength = 100;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public string Name { get; set; } = "";

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; }
}
