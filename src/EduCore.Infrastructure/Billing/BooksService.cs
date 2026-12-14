using EduCore.Domain.Billing;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Billing;

public sealed record ClosedMonthView(DateOnly Month, DateTime ClosedAtUtc, string ClosedByName);

/// <param name="ClosedThrough">The latest closed month: every day up to its end is locked. Null when none is closed.</param>
/// <param name="NextToClose">The only month that can be closed next, or null when it is not over yet (or none is closed, so any month up to <paramref name="LatestClosable"/> can be).</param>
/// <param name="LatestClosable">The last month that is over (the month before the current one).</param>
/// <param name="Closed">Closed months, latest first.</param>
public sealed record BooksView(DateOnly? ClosedThrough, DateOnly? NextToClose, DateOnly LatestClosable, IReadOnlyList<ClosedMonthView> Closed);

public sealed record ReopenInput(string? Reason);

/// <summary>
/// Closing months (managers). A closed month locks the money records dated in it; see
/// <see cref="ClosedMonth"/>. The lock follows the date the money moved (paid on, spent on), so
/// collecting an old month's charge or paying a teacher for an old month today is still allowed.
/// </summary>
public sealed class BooksService(EduCoreDbContext db, CentreClock clock, AuditLog audit, CentreLocks locks)
{
    public const int ReasonMaxLength = 200;
    public const int MaxListed = 24;

    /// <summary>
    /// Runs a money write that checks <see cref="IsClosedAsync"/>: the check and the save hold the
    /// centre's books lock (shared), so a month cannot close between them. Writes do not wait on
    /// each other; closing or reopening a month waits for them, and they wait for it.
    /// </summary>
    public Task<Result<T>> WriteAsync<T>(string busyField, Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken = default) =>
        locks.RunAsync(CentreLocks.Books, exclusive: false, busyField, work, cancellationToken);

    /// <summary>Whether the day falls in a closed month (the latest closed month or before it).</summary>
    public Task<bool> IsClosedAsync(DateOnly day, CancellationToken cancellationToken = default)
    {
        var month = Months.Start(day);
        return db.ClosedMonths.AnyAsync(m => m.Month >= month, cancellationToken);
    }

    public async Task<BooksView> GetAsync(CancellationToken cancellationToken = default)
    {
        var closed = await db.ClosedMonths.AsNoTracking()
            .OrderByDescending(m => m.Month)
            .Take(MaxListed)
            .Select(m => new ClosedMonthView(m.Month, m.CreatedAtUtc, m.ClosedByName))
            .ToListAsync(cancellationToken);
        var latestClosable = LatestClosable();
        DateOnly? through = closed.Count == 0 ? null : closed[0].Month;
        DateOnly? next = through is { } last && last.AddMonths(1) <= latestClosable ? last.AddMonths(1) : null;
        return new BooksView(through, next, latestClosable, closed);
    }

    public async Task<Result<BooksView>> CloseAsync(DateOnly month, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!Months.IsMonthStart(month) || month < Months.Earliest || month > LatestClosable())
        {
            return Result<BooksView>.Invalid("month", ErrorCodes.OutOfRange);
        }

        try
        {
            return await locks.RunAsync(CentreLocks.Books, exclusive: true, "month", ct => CloseLockedAsync(month, actor, ct), cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
        {
            // Another manager closed the same month at the same moment.
            db.ChangeTracker.Clear();
            return Result<BooksView>.Conflict("month", ErrorCodes.AlreadyClosed);
        }
    }

    private async Task<Result<BooksView>> CloseLockedAsync(DateOnly month, Actor actor, CancellationToken cancellationToken)
    {
        var last = await db.ClosedMonths.MaxAsync(m => (DateOnly?)m.Month, cancellationToken);
        if (last is { } through)
        {
            if (month <= through)
            {
                return Result<BooksView>.Conflict("month", ErrorCodes.AlreadyClosed);
            }

            if (month != through.AddMonths(1))
            {
                return Result<BooksView>.Conflict("month", ErrorCodes.NotNext);
            }
        }

        db.ClosedMonths.Add(new ClosedMonth
        {
            Month = month,
            ClosedByUserId = actor.UserId,
            ClosedByName = actor.Name.Length <= ClosedMonth.UserNameMaxLength ? actor.Name : actor.Name[..ClosedMonth.UserNameMaxLength],
        });
        audit.Record(AuditActions.MonthClosed, "month", Months.Format(month));
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return Result<BooksView>.Ok(await GetAsync(cancellationToken));
    }

    /// <summary>Reopens the latest closed month; the reason goes to the audit trail.</summary>
    public async Task<Result<BooksView>> ReopenAsync(DateOnly month, ReopenInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        try
        {
            return await locks.RunAsync(CentreLocks.Books, exclusive: true, "month", ct => ReopenLockedAsync(month, input, ct), cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another manager reopened it first.
            db.ChangeTracker.Clear();
            return Result<BooksView>.NotFound();
        }
    }

    private async Task<Result<BooksView>> ReopenLockedAsync(DateOnly month, ReopenInput input, CancellationToken cancellationToken)
    {
        var row = await db.ClosedMonths.FirstOrDefaultAsync(m => m.Month == month, cancellationToken);
        if (row is null)
        {
            return Result<BooksView>.NotFound();
        }

        var errors = new ValidationErrors();
        var reason = Input.RequiredText(input.Reason, ReasonMaxLength, "reason", errors);
        if (errors.Any)
        {
            return Result<BooksView>.Invalid(errors);
        }

        if (await db.ClosedMonths.AnyAsync(m => m.Month > month, cancellationToken))
        {
            return Result<BooksView>.Conflict("month", ErrorCodes.NotLast);
        }

        db.ClosedMonths.Remove(row);
        audit.Record(AuditActions.MonthReopened, "month", Months.Format(month), new { Reason = reason });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return Result<BooksView>.Ok(await GetAsync(cancellationToken));
    }

    private DateOnly LatestClosable() => Months.Start(clock.Today).AddMonths(-1);
}
