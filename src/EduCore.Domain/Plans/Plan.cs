namespace EduCore.Domain.Plans;

/// <summary>A subscription plan (global). Which features it includes is listed in <see cref="Features"/>.</summary>
public class Plan
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;

    /// <summary>Seeded plan ids.</summary>
    public const int BasicId = 1;

    public const int FullId = 2;

    /// <summary>Between the two: added later, hence the id.</summary>
    public const int StandardId = 3;

    public int Id { get; set; }

    /// <summary>Stable identifier ("basic", "standard", "full"). Unique.</summary>
    public string Code { get; set; } = "";

    public string Name { get; set; } = "";

    public List<PlanFeature> Features { get; set; } = [];
}

/// <summary>A feature included in a plan.</summary>
public class PlanFeature
{
    public const int KeyMaxLength = 50;

    public int PlanId { get; set; }

    public Plan? Plan { get; set; }

    /// <summary>A key from the feature registry in code.</summary>
    public string FeatureKey { get; set; } = "";
}
