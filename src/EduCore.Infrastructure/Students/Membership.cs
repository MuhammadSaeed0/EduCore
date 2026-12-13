using System.Linq.Expressions;
using EduCore.Domain.Students;

namespace EduCore.Infrastructure.Students;

/// <summary>
/// The one rule for "was this student in the group then", used by attendance, monthly charges
/// and reports. An enrollment covers every day from <see cref="Enrollment.EnrolledOn"/> through
/// <see cref="Enrollment.LeftOn"/> inclusive: the leaving date is the student's last day.
/// </summary>
public static class Membership
{
    public static Expression<Func<Enrollment, bool>> OnDay(DateOnly day) =>
        e => e.EnrolledOn <= day && (e.LeftOn == null || e.LeftOn >= day);

    /// <summary>The enrollment covers at least one day of the month starting at <paramref name="month"/>.</summary>
    public static Expression<Func<Enrollment, bool>> DuringMonth(DateOnly month)
    {
        var first = Months.Start(month);
        var last = first.AddMonths(1).AddDays(-1);
        return e => e.EnrolledOn <= last && (e.LeftOn == null || e.LeftOn >= first);
    }
}

public static class Months
{
    /// <summary>Earliest month that can be charged.</summary>
    public static readonly DateOnly Earliest = new(2020, 1, 1);

    public static DateOnly Start(DateOnly day) => new(day.Year, day.Month, 1);

    public static bool IsMonthStart(DateOnly day) => day.Day == 1;

    /// <summary>"yyyy-MM", as months are shown and referenced.</summary>
    public static string Format(DateOnly month) => month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
}
