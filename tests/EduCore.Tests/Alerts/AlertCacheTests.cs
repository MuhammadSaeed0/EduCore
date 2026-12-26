using EduCore.Infrastructure.Alerts;

namespace EduCore.Tests.Alerts;

/// <summary>What the bell shows is worked out once a minute for a centre, not on every page.</summary>
public sealed class AlertCacheTests
{
    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly ManualTime _time = new();
    private int _loads;

    private Task<IReadOnlyList<CentreAlert>> LoadAsync()
    {
        _loads++;
        return Task.FromResult<IReadOnlyList<CentreAlert>>([]);
    }

    [Fact]
    public async Task Works_a_centre_out_again_only_after_a_minute()
    {
        var cache = new AlertCache(_time, TimeSpan.FromMinutes(1));
        await cache.GetAsync(1, LoadAsync);
        _time.Now += TimeSpan.FromSeconds(59);
        await cache.GetAsync(1, LoadAsync);
        Assert.Equal(1, _loads);

        await cache.GetAsync(2, LoadAsync);
        Assert.Equal(2, _loads);

        _time.Now += TimeSpan.FromSeconds(1);
        await cache.GetAsync(1, LoadAsync);
        Assert.Equal(3, _loads);
    }

    [Fact]
    public async Task Works_a_centre_out_at_once_after_its_settings_change()
    {
        var cache = new AlertCache(_time, TimeSpan.FromMinutes(1));
        await cache.GetAsync(1, LoadAsync);
        cache.Clear(1);
        await cache.GetAsync(1, LoadAsync);
        Assert.Equal(2, _loads);
    }

    [Fact]
    public async Task Does_not_keep_what_was_being_worked_out_when_the_settings_changed()
    {
        var cache = new AlertCache(_time, TimeSpan.FromMinutes(1));
        var slow = new TaskCompletionSource<IReadOnlyList<CentreAlert>>();
        var reading = cache.GetAsync(1, () => slow.Task);
        cache.Clear(1);
        slow.SetResult([]);
        await reading;

        await cache.GetAsync(1, LoadAsync);
        Assert.Equal(1, _loads);
    }

    [Fact]
    public async Task Keeps_nothing_when_switched_off()
    {
        var cache = new AlertCache(_time, TimeSpan.Zero);
        await cache.GetAsync(1, LoadAsync);
        await cache.GetAsync(1, LoadAsync);
        Assert.Equal(2, _loads);
    }
}
