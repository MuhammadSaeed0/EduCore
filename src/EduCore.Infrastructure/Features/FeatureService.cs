using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Features;

/// <param name="Key">Feature key.</param>
/// <param name="Tier">The smallest plan that includes it.</param>
/// <param name="IsAvailable">False while the feature is planned but not built.</param>
/// <param name="InPlan">Whether the centre may use it: its plan includes it, or it kept it as an early centre.</param>
/// <param name="IsEnabled">Whether it is on for the centre right now.</param>
/// <param name="PlatformOnly">Only platform admins may switch it.</param>
public sealed record FeatureState(string Key, FeatureTier Tier, bool IsAvailable, bool InPlan, bool IsEnabled, bool PlatformOnly);

public sealed record CentreFeatures(string PlanCode, string PlanName, IReadOnlyList<FeatureState> Features);

public sealed record FeatureToggle(bool Enabled);

/// <summary>
/// Which features the current request's centre may use. A feature is on only when the centre
/// is active, its plan includes the feature (or it kept it from before the plans were split anew), and the centre has not switched it off (or, for
/// features off by default, has switched it on). Nothing is on without a resolved centre.
/// Computed per request from the database, never cached across requests, so a change applies
/// on the next request on every domain of the centre.
/// </summary>
public sealed class FeatureService(EduCoreDbContext db, ITenantContext tenant, AuditLog audit)
{
    private CentreFeatures? _current;

    public async Task<bool> IsEnabledAsync(string key, CancellationToken cancellationToken = default)
    {
        if (FeatureKeys.Find(key) is null)
        {
            return false;
        }

        var current = await CurrentAsync(cancellationToken);
        return current?.Features.Any(f => f.Key == key && f.IsEnabled) == true;
    }

    /// <summary>Keys that are on for the current centre (empty without one).</summary>
    public async Task<IReadOnlyList<string>> EnabledKeysAsync(CancellationToken cancellationToken = default)
    {
        var current = await CurrentAsync(cancellationToken);
        return current is null ? [] : current.Features.Where(f => f.IsEnabled).Select(f => f.Key).ToList();
    }

    /// <summary>The centre's plan and every feature's state, for the centre's settings page.</summary>
    public async Task<Result<CentreFeatures>> ListAsync(CancellationToken cancellationToken = default)
    {
        var current = await CurrentAsync(cancellationToken);
        return current is null ? Result<CentreFeatures>.NotFound() : Result<CentreFeatures>.Ok(current);
    }

    /// <summary>Switches a feature of the centre's plan on or off. Platform-only features need
    /// <paramref name="byPlatform"/>: a centre's managers get a conflict for them.</summary>
    public async Task<Result<FeatureState>> SetAsync(string key, FeatureToggle input, Actor actor, bool byPlatform = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);

        if (FeatureKeys.Find(key) is not { } definition)
        {
            return Result<FeatureState>.NotFound();
        }

        if (definition.PlatformOnly && !byPlatform)
        {
            return Result<FeatureState>.Conflict("key", ErrorCodes.PlatformOnly);
        }

        var current = await CurrentAsync(cancellationToken);
        if (current is null)
        {
            return Result<FeatureState>.NotFound();
        }

        if (!current.Features.Single(f => f.Key == key).InPlan)
        {
            return Result<FeatureState>.Conflict("key", ErrorCodes.NotInPlan);
        }

        for (var attempt = 1; ; attempt++)
        {
            var row = await db.CentreFeatures.FirstOrDefaultAsync(f => f.FeatureKey == key, cancellationToken);
            if (row is null)
            {
                row = new CentreFeature { FeatureKey = key };
                db.CentreFeatures.Add(row);
            }

            row.IsEnabled = input.Enabled;
            row.UpdatedByUserId = actor.UserId;
            row.UpdatedAtUtc = DateTime.UtcNow;
            audit.Record(AuditActions.FeatureSet, "feature", key, new { input.Enabled });
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                break;
            }
            catch (DbUpdateException exception) when (attempt < 3 && DbErrors.IsUniqueViolation(exception))
            {
                // Two managers switched the same feature at once: the other one created the row.
                db.ChangeTracker.Clear();
            }
        }

        db.ChangeTracker.Clear();
        _current = null;
        var updated = await CurrentAsync(cancellationToken);
        return Result<FeatureState>.Ok(updated!.Features.Single(f => f.Key == key));
    }

    private async Task<CentreFeatures?> CurrentAsync(CancellationToken cancellationToken)
    {
        if (_current is not null)
        {
            return _current;
        }

        if (!tenant.IsResolved)
        {
            return null;
        }

        var centreId = tenant.CentreId;
        var centre = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new
            {
                c.Status,
                c.IsEarlyCentre,
                c.Plan!.Code,
                c.Plan.Name,
                Keys = c.Plan.Features.Select(f => f.FeatureKey).ToList(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (centre is null)
        {
            return null;
        }

        var choices = await db.CentreFeatures.AsNoTracking()
            .ToDictionaryAsync(f => f.FeatureKey, f => f.IsEnabled, StringComparer.Ordinal, cancellationToken);
        var active = centre.Status == Domain.Centres.CentreStatus.Active;
        var states = FeatureKeys.All.Select(feature =>
        {
            var inPlan = centre.Keys.Contains(feature.Key)
                || (centre.IsEarlyCentre && FeatureKeys.KeptByEarlyCentres.Contains(feature.Key));
            var chosen = choices.TryGetValue(feature.Key, out var enabled) ? enabled : feature.OnByDefault;
            return new FeatureState(feature.Key, feature.Tier, feature.IsAvailable, inPlan, active && inPlan && chosen, feature.PlatformOnly);
        }).ToList();

        _current = new CentreFeatures(centre.Code, centre.Name, states);
        return _current;
    }
}
