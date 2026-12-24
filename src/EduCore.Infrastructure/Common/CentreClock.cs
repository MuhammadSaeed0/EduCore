namespace EduCore.Infrastructure.Common;

/// <summary>Calendar dates as seen by the centres (Egypt time), not the server's time zone.</summary>
public sealed class CentreClock(TimeProvider time)
{
    private static readonly TimeZoneInfo Zone = FindZone();

    public DateOnly Today => DateOnly.FromDateTime(Now);

    /// <summary>The date and time in Cairo now.</summary>
    public DateTime Now => TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime;

    /// <summary>A moment stored in UTC, as the date and time in Cairo.</summary>
    public static DateTime InCairo(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    private static TimeZoneInfo FindZone()
    {
        foreach (var id in new[] { "Africa/Cairo", "Egypt Standard Time" })
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            {
                return zone;
            }
        }

        return TimeZoneInfo.Utc;
    }
}
