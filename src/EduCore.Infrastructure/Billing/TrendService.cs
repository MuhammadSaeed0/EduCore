using EduCore.Domain.Attendance;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Billing;

/// <summary>
/// One month of the trend, with the profit report's definitions: money by the date it moved,
/// voided rows left out, refunds taken off what was collected. A figure is null when its feature is off.
/// </summary>
public sealed record TrendMonth(
    DateOnly Month,
    int? CollectedPiasters,
    int? ExpensesPiasters,
    int? PayoutsPiasters,
    int? NetPiasters,
    int? Present,
    int? Recorded);

/// <summary>The last six months, oldest first, ending with the current one.</summary>
public sealed record TrendReport(IReadOnlyList<TrendMonth> Months);

/// <summary>The home page's last six months: one grouped query for each series the centre has.</summary>
public sealed class TrendService(EduCoreDbContext db, CentreClock clock, FeatureService features)
{
    private const int MonthCount = 6;

    private sealed record MonthSum(int Year, int Month, int Amount);

    public async Task<TrendReport> GetAsync(CancellationToken cancellationToken = default)
    {
        var current = Months.Start(clock.Today);
        var from = current.AddMonths(1 - MonthCount);
        var to = current.AddMonths(1);

        var billing = await features.IsEnabledAsync(FeatureKeys.Billing, cancellationToken);
        var withExpenses = billing && await features.IsEnabledAsync(FeatureKeys.Expenses, cancellationToken);
        var withPayouts = billing && await features.IsEnabledAsync(FeatureKeys.TeacherPayroll, cancellationToken);
        var withAttendance = await features.IsEnabledAsync(FeatureKeys.Attendance, cancellationToken);

        var cash = await SumsAsync(billing, db.Payments
            .Where(p => p.PaidOn >= from && p.PaidOn < to && p.VoidedAtUtc == null)
            .GroupBy(p => new { p.PaidOn.Year, p.PaidOn.Month })
            .Select(g => new MonthSum(g.Key.Year, g.Key.Month, g.Sum(p => p.AmountPiasters))), cancellationToken);
        var refunds = await SumsAsync(billing, db.Refunds
            .Where(r => r.RefundedOn >= from && r.RefundedOn < to)
            .GroupBy(r => new { r.RefundedOn.Year, r.RefundedOn.Month })
            .Select(g => new MonthSum(g.Key.Year, g.Key.Month, g.Sum(r => r.AmountPiasters))), cancellationToken);
        var expenses = await SumsAsync(withExpenses, db.Expenses
            .Where(e => e.SpentOn >= from && e.SpentOn < to && e.VoidedAtUtc == null)
            .GroupBy(e => new { e.SpentOn.Year, e.SpentOn.Month })
            .Select(g => new MonthSum(g.Key.Year, g.Key.Month, g.Sum(e => e.AmountPiasters))), cancellationToken);
        var payouts = await SumsAsync(withPayouts, db.TeacherPayouts
            .Where(p => p.PaidOn >= from && p.PaidOn < to && p.VoidedAtUtc == null)
            .GroupBy(p => new { p.PaidOn.Year, p.PaidOn.Month })
            .Select(g => new MonthSum(g.Key.Year, g.Key.Month, g.Sum(p => p.AmountPiasters))), cancellationToken);
        var attendance = withAttendance
            ? await db.AttendanceRecords.AsNoTracking()
                .Where(r => r.Session!.Date >= from && r.Session.Date < to)
                .GroupBy(r => new { r.Session!.Date.Year, r.Session.Date.Month })
                .Select(g => new { g.Key.Year, g.Key.Month, Present = g.Count(r => r.Status == AttendanceStatus.Present), Recorded = g.Count() })
                .ToDictionaryAsync(g => new DateOnly(g.Year, g.Month, 1), g => (g.Present, g.Recorded), cancellationToken)
            : null;

        return new TrendReport([.. Enumerable.Range(0, MonthCount).Select(i =>
        {
            var month = from.AddMonths(i);
            int? collected = cash is null ? null : cash.GetValueOrDefault(month) - refunds!.GetValueOrDefault(month);
            var spent = expenses?.GetValueOrDefault(month);
            var paidOut = payouts?.GetValueOrDefault(month);
            var records = attendance?.GetValueOrDefault(month);
            return new TrendMonth(
                month, collected, spent, paidOut, collected - (spent ?? 0) - (paidOut ?? 0), records?.Present, records?.Recorded);
        })]);
    }

    /// <summary>Totals by month, or null for a series the centre does not have.</summary>
    private static async Task<Dictionary<DateOnly, int>?> SumsAsync(bool wanted, IQueryable<MonthSum> sums, CancellationToken cancellationToken) =>
        wanted
            ? await sums.ToDictionaryAsync(s => new DateOnly(s.Year, s.Month, 1), s => s.Amount, cancellationToken)
            : null;
}
