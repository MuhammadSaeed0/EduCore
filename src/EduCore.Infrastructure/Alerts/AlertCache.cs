using System.Collections.Concurrent;

namespace EduCore.Infrastructure.Alerts;

/// <summary>
/// The alerts of each centre, kept for a short while: the bell is on every page. Nothing about a
/// person is kept here; roles, features and dismissals are applied to what comes out.
/// </summary>
public sealed class AlertCache(TimeProvider time, TimeSpan keepFor)
{
    private readonly ConcurrentDictionary<int, (DateTimeOffset Until, IReadOnlyList<CentreAlert> Alerts)> _centres = new();
    private readonly ConcurrentDictionary<int, int> _clears = new();

    public async Task<IReadOnlyList<CentreAlert>> GetAsync(int centreId, Func<Task<IReadOnlyList<CentreAlert>>> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        var now = time.GetUtcNow();
        if (_centres.TryGetValue(centreId, out var kept) && now < kept.Until)
        {
            return kept.Alerts;
        }

        var clears = _clears.GetValueOrDefault(centreId);
        var alerts = await load();
        // Settings changed meanwhile: this answer was worked out with the old ones.
        if (keepFor > TimeSpan.Zero && _clears.GetValueOrDefault(centreId) == clears)
        {
            _centres[centreId] = (now + keepFor, alerts);
        }

        return alerts;
    }

    public void Clear(int centreId)
    {
        _clears.AddOrUpdate(centreId, 1, (_, count) => count + 1);
        _centres.TryRemove(centreId, out _);
    }
}
