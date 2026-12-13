using EduCore.Domain.Common;

namespace EduCore.Domain.Plans;

/// <summary>
/// A centre's own choice to switch a feature of its plan on or off. Without a row the
/// feature's default applies. Whether the plan includes the feature is checked separately.
/// </summary>
public class CentreFeature : ITenantEntity
{
    public int Id { get; set; }

    public int CentreId { get; set; }

    public string FeatureKey { get; set; } = "";

    public bool IsEnabled { get; set; }

    public int? UpdatedByUserId { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}
