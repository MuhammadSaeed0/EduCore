using EduCore.Domain.Plans;

namespace EduCore.Infrastructure.Limits;

/// <summary>
/// The caps each plan brings. They apply to a centre until the platform sets its own number (or no
/// cap) for that limit, and never to centres from before the plans had caps
/// (<see cref="Domain.Centres.Centre.IsEarlyCentre"/>). Every other limit is open on every plan.
/// </summary>
public static class PlanLimits
{
    /// <summary>What the plan sets by itself; null where it sets nothing.</summary>
    public static int? Of(int planId, bool isEarlyCentre, string key) => isEarlyCentre ? null : (planId, key) switch
    {
        (Plan.BasicId, LimitKeys.Students) => 150,
        (Plan.StandardId, LimitKeys.Students) => 400,
        (Plan.FullId, LimitKeys.Students) => 800,
        // Managers and employees; teachers' own accounts are not counted.
        (Plan.BasicId, LimitKeys.Staff) => 3,
        (Plan.StandardId, LimitKeys.Staff) => 6,
        (Plan.FullId, LimitKeys.Staff) => 10,
        _ => null,
    };

    /// <summary>The cap that applies: the platform's own choice for the centre, else the plan's. Null: none.</summary>
    public static int? Effective(int planId, bool isEarlyCentre, string key, OwnLimit? own) =>
        own is null ? Of(planId, isEarlyCentre, key) : own.IsUnlimited ? null : own.Value;
}

/// <summary>What the platform set for one limit of a centre.</summary>
public sealed record OwnLimit(int Value, bool IsUnlimited);
