using EduCore.Domain.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Billing;

public sealed record OverdueItem(
    int StudentId,
    string StudentName,
    string? Phone,
    string? GuardianPhone,
    string GradeName,
    bool IsActive,
    int Months,
    DateOnly OldestMonth,
    int RemainingPiasters,
    int ThisMonthPiasters,
    int OneMonthLatePiasters,
    int TwoMonthsLatePiasters,
    int OlderPiasters);

/// <summary>What is owed for charges of one age: 0 this month, 1 last month, 2 two months ago, 3 three months ago or older.</summary>
public sealed record AgingBucket(int Age, int Students, int AmountPiasters);

/// <summary>Everything owed up to this month, by how old the charges are.</summary>
public sealed record AgingSummary(DateOnly Month, int Students, int RemainingPiasters, IReadOnlyList<AgingBucket> Buckets);

public sealed record MonthlyGroupLine(
    int GroupId,
    string GroupName,
    int TeacherId,
    string TeacherName,
    int Charges,
    int AmountPiasters,
    int DiscountPiasters,
    int NetPiasters,
    int CollectedPiasters,
    int RemainingPiasters);

/// <summary>Received by one method (payments not voided) and given back by it; every method is listed, unused ones as zero.</summary>
public sealed record MethodLine(PaymentMethod Method, int Payments, int AmountPiasters, int RefundedPiasters);

public sealed record MonthlyTeacherLine(int TeacherId, string TeacherName, int Groups, int NetPiasters, int CollectedPiasters, int RemainingPiasters);

/// <summary>
/// One month's figures.
/// <para>
/// Charges, discounts, net, collected and remaining are about the month's charges:
/// "collected" is what payments that are not voided allocated to them, whenever paid.
/// </para>
/// <para>
/// Cash received is different: payments (not voided) dated in the month, whatever months they paid for.
/// Refunded is what was given back in the month, whenever it had been paid.
/// </para>
/// </summary>
public sealed record MonthlyReport(
    DateOnly Month,
    int Charges,
    int AmountPiasters,
    int DiscountPiasters,
    int NetPiasters,
    int CollectedPiasters,
    int RemainingPiasters,
    int CashReceivedPiasters,
    int Payments,
    int VoidedPayments,
    int RefundedPiasters,
    IReadOnlyList<MethodLine> Methods,
    IReadOnlyList<MonthlyGroupLine> Groups,
    IReadOnlyList<MonthlyTeacherLine> Teachers);

/// <summary>Who took the day's payments (not voided), with the name they had on the latest one.</summary>
public sealed record DailyRecorderLine(int UserId, string Name, int Payments, int AmountPiasters);

public sealed record DailyReceipt(
    int Id,
    int ReceiptNumber,
    int StudentId,
    string StudentName,
    int AmountPiasters,
    PaymentMethod Method,
    string RecordedByName,
    DateTime CreatedAtUtc,
    bool IsVoided);

/// <summary>Money given back that day, whenever it had been paid.</summary>
public sealed record DailyRefund(
    int Id,
    int PaymentId,
    int ReceiptNumber,
    int StudentId,
    string StudentName,
    int AmountPiasters,
    PaymentMethod Method,
    string Reason,
    string RecordedByName,
    DateTime CreatedAtUtc);

/// <summary>
/// One day's cash, by payment date; <see cref="Methods"/> splits what was received and given back
/// by how it was paid, so the cash in the drawer is clear. Everyone who sees the page sees the
/// refunds: they came out of the same drawer. <see cref="ExpensesPiasters"/> and <see cref="PayoutsPiasters"/>
/// are null when not shown (only managers see them, each when its feature is on);
/// <see cref="NetPiasters"/> subtracts only what is shown.
/// </summary>
public sealed record DailyCashReport(
    DateOnly Date,
    int ReceivedPiasters,
    int Payments,
    int VoidedPayments,
    int RefundedPiasters,
    int? ExpensesPiasters,
    int? PayoutsPiasters,
    int NetPiasters,
    IReadOnlyList<MethodLine> Methods,
    IReadOnlyList<DailyRecorderLine> Recorders,
    IReadOnlyList<DailyReceipt> Receipts,
    IReadOnlyList<DailyRefund> Refunds);

public sealed class BillingReportService(EduCoreDbContext db, CentreClock clock)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    /// <summary>Oldest age bucket: charges of three months ago or older.</summary>
    public const int OldestAge = 3;

    /// <summary>
    /// Students who still owe money for the current month or earlier (charges generated early
    /// for later months are not due yet), with what they owe by age. <paramref name="minAge"/>
    /// keeps only students owing for a charge at least that many months old (0 to 3). Largest amounts first.
    /// </summary>
    public Task<PagedResult<OverdueItem>> OverdueAsync(int page, int pageSize, int minAge = 0, CancellationToken cancellationToken = default) =>
        OverdueAsync(page, pageSize, MaxPageSize, minAge, cancellationToken);

    /// <summary>The overdue list with every matching row on one page (up to the export cap; Total tells if more matched).</summary>
    public Task<PagedResult<OverdueItem>> OverdueAllAsync(int minAge = 0, CancellationToken cancellationToken = default) =>
        OverdueAsync(1, ExportLimits.MaxRows, ExportLimits.MaxRows, minAge, cancellationToken);

    private async Task<PagedResult<OverdueItem>> OverdueAsync(int page, int pageSize, int maxPageSize, int minAge, CancellationToken cancellationToken)
    {
        page = Math.Clamp(page, 1, StudentQuery.MaxPage);
        pageSize = Math.Clamp(pageSize, 1, maxPageSize);
        minAge = Math.Clamp(minAge, 0, OldestAge);
        var currentMonth = Months.Start(clock.Today);
        var lastMonth = currentMonth.AddMonths(-1);
        var twoMonthsAgo = currentMonth.AddMonths(-2);
        var oldestAllowed = currentMonth.AddMonths(-minAge);

        var owing = Owing(currentMonth)
            .GroupBy(c => c.StudentId)
            .Select(g => new
            {
                StudentId = g.Key,
                Months = g.Select(c => c.Month).Distinct().Count(),
                OldestMonth = g.Min(c => c.Month),
                Remaining = g.Sum(c => c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters),
                ThisMonth = g.Sum(c => c.Month == currentMonth ? c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters : 0),
                OneMonth = g.Sum(c => c.Month == lastMonth ? c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters : 0),
                TwoMonths = g.Sum(c => c.Month == twoMonthsAgo ? c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters : 0),
                Older = g.Sum(c => c.Month < twoMonthsAgo ? c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters : 0),
            })
            .Where(o => o.OldestMonth <= oldestAllowed);

        var total = await owing.CountAsync(cancellationToken);
        var items = await owing
            .Join(db.Students, o => o.StudentId, s => s.Id, (o, s) => new { o, s })
            .OrderByDescending(x => x.o.Remaining).ThenBy(x => x.s.FullName).ThenBy(x => x.s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new OverdueItem(
                x.s.Id, x.s.FullName, x.s.Phone, x.s.GuardianPhone, x.s.Grade!.Name, x.s.IsActive, x.o.Months, x.o.OldestMonth, x.o.Remaining,
                x.o.ThisMonth, x.o.OneMonth, x.o.TwoMonths, x.o.Older))
            .ToListAsync(cancellationToken);
        return new PagedResult<OverdueItem>(items, total, page, pageSize);
    }

    /// <summary>Totals of everything owed up to this month, by age (every age listed, empty ones as zero).</summary>
    public async Task<AgingSummary> AgingAsync(CancellationToken cancellationToken = default)
    {
        var currentMonth = Months.Start(clock.Today);
        var lastMonth = currentMonth.AddMonths(-1);
        var twoMonthsAgo = currentMonth.AddMonths(-2);
        var owing = Owing(currentMonth);

        var rows = await owing
            .GroupBy(c => c.Month == currentMonth ? 0 : c.Month == lastMonth ? 1 : c.Month == twoMonthsAgo ? 2 : OldestAge)
            .Select(g => new
            {
                Age = g.Key,
                Students = g.Select(c => c.StudentId).Distinct().Count(),
                Amount = g.Sum(c => c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters),
            })
            .ToListAsync(cancellationToken);
        var students = await owing.Select(c => c.StudentId).Distinct().CountAsync(cancellationToken);
        var buckets = Enumerable.Range(0, OldestAge + 1)
            .Select(age => rows.FirstOrDefault(r => r.Age == age) is { } r
                ? new AgingBucket(age, r.Students, r.Amount)
                : new AgingBucket(age, 0, 0))
            .ToList();
        return new AgingSummary(currentMonth, students, buckets.Sum(b => b.AmountPiasters), buckets);
    }

    /// <summary>Charges of this month or earlier with something left to pay.</summary>
    private IQueryable<Domain.Billing.MonthlyCharge> Owing(DateOnly currentMonth) =>
        db.MonthlyCharges.AsNoTracking()
            .Where(c => c.Month <= currentMonth && c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters > 0);

    public async Task<Result<MonthlyReport>> MonthlyAsync(DateOnly month, CancellationToken cancellationToken = default)
    {
        if (!Months.IsMonthStart(month) || month < Months.Earliest)
        {
            return Result<MonthlyReport>.Invalid("month", ErrorCodes.OutOfRange);
        }

        var groups = await db.MonthlyCharges.AsNoTracking()
            .Where(c => c.Month == month)
            .GroupBy(c => new { c.GroupId, c.Group!.Name, c.Group.TeacherId, TeacherName = c.Group.Teacher!.FullName })
            .Select(g => new MonthlyGroupLine(
                g.Key.GroupId,
                g.Key.Name,
                g.Key.TeacherId,
                g.Key.TeacherName,
                g.Count(),
                g.Sum(c => c.AmountPiasters),
                g.Sum(c => c.DiscountPiasters),
                g.Sum(c => c.AmountPiasters - c.DiscountPiasters),
                g.Sum(c => c.PaidPiasters),
                g.Sum(c => c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters)))
            .ToListAsync(cancellationToken);
        groups = [.. groups.OrderBy(g => g.GroupName, StringComparer.Ordinal).ThenBy(g => g.GroupId)];

        var teachers = groups
            .GroupBy(g => new { g.TeacherId, g.TeacherName })
            .Select(t => new MonthlyTeacherLine(
                t.Key.TeacherId,
                t.Key.TeacherName,
                t.Count(),
                t.Sum(g => g.NetPiasters),
                t.Sum(g => g.CollectedPiasters),
                t.Sum(g => g.RemainingPiasters)))
            .OrderBy(t => t.TeacherName, StringComparer.Ordinal).ThenBy(t => t.TeacherId)
            .ToList();

        var next = month.AddMonths(1);
        var cash = await db.Payments.AsNoTracking()
            .Where(p => p.PaidOn >= month && p.PaidOn < next)
            .GroupBy(p => new { Voided = p.VoidedAtUtc != null, p.Method })
            .Select(g => new { g.Key.Voided, g.Key.Method, Count = g.Count(), Amount = g.Sum(p => p.AmountPiasters) })
            .ToListAsync(cancellationToken);
        var counted = cash.Where(c => !c.Voided).ToList();
        var refunds = await db.Refunds.AsNoTracking()
            .Where(r => r.RefundedOn >= month && r.RefundedOn < next)
            .GroupBy(r => r.Method)
            .Select(g => new { Method = g.Key, Amount = g.Sum(r => r.AmountPiasters) })
            .ToListAsync(cancellationToken);
        var methods = ByMethod(counted.Select(c => (c.Method, c.Count, c.Amount)), refunds.Select(r => (r.Method, r.Amount)));

        return Result<MonthlyReport>.Ok(new MonthlyReport(
            month,
            groups.Sum(g => g.Charges),
            groups.Sum(g => g.AmountPiasters),
            groups.Sum(g => g.DiscountPiasters),
            groups.Sum(g => g.NetPiasters),
            groups.Sum(g => g.CollectedPiasters),
            groups.Sum(g => g.RemainingPiasters),
            counted.Sum(c => c.Amount),
            counted.Sum(c => c.Count),
            cash.Where(c => c.Voided).Sum(c => c.Count),
            refunds.Sum(r => r.Amount),
            methods,
            groups,
            teachers));
    }

    /// <summary>
    /// One day's cash for closing the drawer: every payment dated that day (in receipt order), the
    /// total of those not voided, and that total per person who recorded them, largest first.
    /// Expenses and teacher payouts dated that day are added only when asked for.
    /// </summary>
    public async Task<Result<DailyCashReport>> DailyAsync(
        DateOnly? day, bool withExpenses, bool withPayouts, CancellationToken cancellationToken = default)
    {
        var date = day ?? clock.Today;
        if (date > clock.Today)
        {
            return Result<DailyCashReport>.Invalid("date", ErrorCodes.InFuture);
        }

        if (date < Months.Earliest)
        {
            return Result<DailyCashReport>.Invalid("date", ErrorCodes.OutOfRange);
        }

        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.PaidOn == date)
            .OrderBy(p => p.ReceiptNumber)
            .Select(p => new
            {
                Receipt = new DailyReceipt(
                    p.Id, p.ReceiptNumber, p.StudentId, p.Student!.FullName, p.AmountPiasters, p.Method, p.RecordedByName, p.CreatedAtUtc, p.VoidedAtUtc != null),
                p.RecordedByUserId,
            })
            .ToListAsync(cancellationToken);
        var counted = payments.Where(p => !p.Receipt.IsVoided).ToList();
        var recorders = counted
            .GroupBy(p => p.RecordedByUserId)
            .Select(g => new DailyRecorderLine(
                g.Key,
                g.OrderByDescending(p => p.Receipt.CreatedAtUtc).First().Receipt.RecordedByName,
                g.Count(),
                g.Sum(p => p.Receipt.AmountPiasters)))
            .OrderByDescending(l => l.AmountPiasters).ThenBy(l => l.Name, StringComparer.Ordinal)
            .ToList();

        var refunds = await db.Refunds.AsNoTracking()
            .Where(r => r.RefundedOn == date)
            .OrderBy(r => r.Id)
            .Select(r => new DailyRefund(
                r.Id, r.PaymentId, r.Payment!.ReceiptNumber, r.Payment.StudentId, r.Payment.Student!.FullName,
                r.AmountPiasters, r.Method, r.Reason, r.RecordedByName, r.CreatedAtUtc))
            .ToListAsync(cancellationToken);

        int? expenses = withExpenses
            ? await db.Expenses.AsNoTracking().Where(e => e.SpentOn == date && e.VoidedAtUtc == null)
                .SumAsync(e => (int?)e.AmountPiasters, cancellationToken) ?? 0
            : null;
        int? payouts = withPayouts
            ? await db.TeacherPayouts.AsNoTracking().Where(p => p.PaidOn == date && p.VoidedAtUtc == null)
                .SumAsync(p => (int?)p.AmountPiasters, cancellationToken) ?? 0
            : null;

        var received = counted.Sum(p => p.Receipt.AmountPiasters);
        var refunded = refunds.Sum(r => r.AmountPiasters);
        return Result<DailyCashReport>.Ok(new DailyCashReport(
            date,
            received,
            counted.Count,
            payments.Count - counted.Count,
            refunded,
            expenses,
            payouts,
            received - refunded - (expenses ?? 0) - (payouts ?? 0),
            ByMethod(counted.Select(p => (p.Receipt.Method, 1, p.Receipt.AmountPiasters)), refunds.Select(r => (r.Method, r.AmountPiasters))),
            recorders,
            [.. payments.Select(p => p.Receipt)],
            refunds));
    }

    /// <summary>Every method in order, with its count, amount and refunds (zero when unused).</summary>
    private static List<MethodLine> ByMethod(
        IEnumerable<(PaymentMethod Method, int Count, int Amount)> rows, IEnumerable<(PaymentMethod Method, int Amount)> refunds)
    {
        var list = rows.ToList();
        var back = refunds.ToList();
        return [.. Enum.GetValues<PaymentMethod>().Select(m => new MethodLine(
            m,
            list.Where(r => r.Method == m).Sum(r => r.Count),
            list.Where(r => r.Method == m).Sum(r => r.Amount),
            back.Where(r => r.Method == m).Sum(r => r.Amount)))];
    }
}
