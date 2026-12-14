using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EduCore.Tests.Infrastructure;

/// <summary>
/// Runs a test action just before the API saves changes that match a condition, to stage what a
/// concurrent request would do in between a read and a save. Disarmed after the given number of
/// runs; tests in the API collection run one at a time, so only the test that armed it sees it.
/// </summary>
public sealed class SaveHook : SaveChangesInterceptor
{
    private readonly Lock _gate = new();
    private Func<DbContext, bool>? _when;
    private Func<Task>? _action;
    private int _remaining;

    public int Runs { get; private set; }

    public void Arm(Func<DbContext, bool> when, Func<Task> action, int times = 1)
    {
        lock (_gate)
        {
            (_when, _action, _remaining, Runs) = (when, action, times, 0);
        }
    }

    public void Disarm()
    {
        lock (_gate)
        {
            (_when, _action, _remaining) = (null, null, 0);
        }
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Func<Task>? action = null;
        lock (_gate)
        {
            if (_remaining > 0 && eventData.Context is { } context && _when!(context))
            {
                _remaining--;
                Runs++;
                action = _action;
            }
        }

        if (action is not null)
        {
            await action();
        }

        return result;
    }
}
