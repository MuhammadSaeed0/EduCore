using EduCore.Infrastructure.Limits;
using EduCore.Domain.Billing;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Billing;

public sealed record ChargeView(
    int Id,
    int StudentId,
    string StudentName,
    int GroupId,
    string GroupName,
    DateOnly Month,
    int AmountPiasters,
    int DiscountPiasters,
    string? DiscountReason,
    int NetPiasters,
    int PaidPiasters,
    int RemainingPiasters);

public enum ChargeStatusFilter
{
    All,
    Unpaid,
    Paid,
}

public sealed record ChargeQuery(
    DateOnly? Month = null,
    int? GroupId = null,
    int? StudentId = null,
    ChargeStatusFilter Status = ChargeStatusFilter.All,
    int Page = 1,
    int PageSize = ChargeQuery.DefaultPageSize)
{
    public const int DefaultPageSize = 100;
    public const int MaxPageSize = 200;
}

public sealed record GenerateResult(DateOnly Month, int Created, int AlreadyExisting);

public sealed record DiscountInput(int DiscountPiasters, string? Reason);

/// <summary>
/// Monthly charges. A month is charged in full to every student whose enrollment covers any day
/// of it (<see cref="Membership.DuringMonth"/>); groups with no fee are skipped. Generating is
/// safe to repeat: existing charges are kept as they are and only missing ones are added.
/// </summary>
public sealed class ChargeService(EduCoreDbContext db, CentreClock clock, AuditLog audit, BooksService books, LimitService limits)
{
    public async Task<Result<GenerateResult>> GenerateAsync(DateOnly month, CancellationToken cancellationToken = default)
    {
        var latest = Months.Start(clock.Today).AddMonths(1);
        if (!Months.IsMonthStart(month) || month < Months.Earliest || month > latest)
        {
            return Result<GenerateResult>.Invalid("month", ErrorCodes.OutOfRange);
        }

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await books.WriteAsync("month", ct => GenerateLockedAsync(month, ct), cancellationToken);
            }
            catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception) && attempt < 3)
            {
                // Another run for the same month added some of these first; recount and add the rest.
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
            {
                db.ChangeTracker.Clear();
                return Result<GenerateResult>.Conflict("month", ErrorCodes.Busy);
            }
        }
    }

    private async Task<Result<GenerateResult>> GenerateLockedAsync(DateOnly month, CancellationToken cancellationToken)
    {
        if (await books.IsClosedAsync(month, cancellationToken))
        {
            return Result<GenerateResult>.Conflict("month", ErrorCodes.MonthClosed);
        }

        var due = await db.Enrollments.AsNoTracking()
            .Where(Membership.DuringMonth(month))
            .Where(e => e.Group!.MonthlyFeePiasters > 0)
            .Select(e => new { e.StudentId, e.GroupId, Fee = e.Group!.MonthlyFeePiasters })
            .Distinct()
            .ToListAsync(cancellationToken);
        var existing = (await db.MonthlyCharges.AsNoTracking()
                .Where(c => c.Month == month)
                .Select(c => new { c.StudentId, c.GroupId })
                .ToListAsync(cancellationToken))
            .ToHashSet();

        var missing = due.Where(d => !existing.Contains(new { d.StudentId, d.GroupId })).ToList();

        // All of the month's missing charges or none: a run that does not fit adds nothing.
        if (await limits.RefusalAsync(LimitKeys.Charges, missing.Count, cancellationToken) is { } refusal)
        {
            return Result<GenerateResult>.LimitReached(refusal);
        }

        db.MonthlyCharges.AddRange(missing.Select(d => new MonthlyCharge
        {
            StudentId = d.StudentId,
            GroupId = d.GroupId,
            Month = month,
            AmountPiasters = d.Fee,
        }));
        if (missing.Count > 0)
        {
            audit.Record(AuditActions.ChargesGenerated, "month", Months.Format(month),
                new { Created = missing.Count, Existing = due.Count - missing.Count });
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result<GenerateResult>.Ok(new GenerateResult(month, missing.Count, due.Count - missing.Count));
    }

    public async Task<PagedResult<ChargeView>> ListAsync(ChargeQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = Math.Clamp(query.Page, 1, StudentQuery.MaxPage);
        var pageSize = Math.Clamp(query.PageSize, 1, ChargeQuery.MaxPageSize);

        var charges = db.MonthlyCharges.AsNoTracking();
        if (query.Month is { } month)
        {
            charges = charges.Where(c => c.Month == Months.Start(month));
        }

        if (query.GroupId is { } groupId)
        {
            charges = charges.Where(c => c.GroupId == groupId);
        }

        if (query.StudentId is { } studentId)
        {
            charges = charges.Where(c => c.StudentId == studentId);
        }

        charges = query.Status switch
        {
            ChargeStatusFilter.Unpaid => charges.Where(c => c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters > 0),
            ChargeStatusFilter.Paid => charges.Where(c => c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters == 0),
            _ => charges,
        };

        var total = await charges.CountAsync(cancellationToken);
        var items = await charges
            .OrderByDescending(c => c.Month).ThenBy(c => c.Student!.FullName).ThenBy(c => c.Group!.Name).ThenBy(c => c.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(ToView)
            .ToListAsync(cancellationToken);
        return new PagedResult<ChargeView>(items, total, page, pageSize);
    }

    public async Task<Result<ChargeView>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var charge = await db.MonthlyCharges.AsNoTracking().Where(c => c.Id == id).Select(ToView).FirstOrDefaultAsync(cancellationToken);
        return charge is null ? Result<ChargeView>.NotFound() : Result<ChargeView>.Ok(charge);
    }

    /// <summary>Sets the discount; what is already paid must still fit in the new net amount.</summary>
    public async Task<Result<ChargeView>> SetDiscountAsync(int id, DiscountInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await books.WriteAsync("discountPiasters", ct => SetDiscountLockedAsync(id, input, ct), cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 3)
            {
                // A payment changed the charge meanwhile; check again against the new paid amount.
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return Result<ChargeView>.Conflict("discountPiasters", ErrorCodes.Busy);
            }
        }
    }

    private async Task<Result<ChargeView>> SetDiscountLockedAsync(int id, DiscountInput input, CancellationToken cancellationToken)
    {
        var charge = await db.MonthlyCharges.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (charge is null)
        {
            return Result<ChargeView>.NotFound();
        }

        var errors = new ValidationErrors();
        var reason = Input.OptionalText(input.Reason, MonthlyCharge.DiscountReasonMaxLength, "reason", errors);
        if (input.DiscountPiasters < 0 || input.DiscountPiasters > charge.AmountPiasters)
        {
            errors.Add("discountPiasters", ErrorCodes.OutOfRange);
        }

        if (errors.Any)
        {
            return Result<ChargeView>.Invalid(errors);
        }

        if (await books.IsClosedAsync(charge.Month, cancellationToken))
        {
            return Result<ChargeView>.Conflict("discountPiasters", ErrorCodes.MonthClosed);
        }

        if (charge.AmountPiasters - input.DiscountPiasters < charge.PaidPiasters)
        {
            return Result<ChargeView>.Conflict("discountPiasters", ErrorCodes.BelowPaid);
        }

        charge.DiscountPiasters = input.DiscountPiasters;
        charge.DiscountReason = input.DiscountPiasters == 0 ? null : reason;
        audit.Record(AuditActions.ChargeDiscountSet, "charge", charge.Id,
            new { charge.StudentId, charge.GroupId, Month = Months.Format(charge.Month), input.DiscountPiasters, Reason = charge.DiscountReason });

        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    private static readonly System.Linq.Expressions.Expression<Func<MonthlyCharge, ChargeView>> ToView = c => new ChargeView(
        c.Id,
        c.StudentId,
        c.Student!.FullName,
        c.GroupId,
        c.Group!.Name,
        c.Month,
        c.AmountPiasters,
        c.DiscountPiasters,
        c.DiscountReason,
        c.AmountPiasters - c.DiscountPiasters,
        c.PaidPiasters,
        c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters);
}
