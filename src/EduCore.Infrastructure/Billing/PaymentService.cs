using EduCore.Domain.Billing;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Billing;

public sealed record AllocationInput(int ChargeId, int AmountPiasters);

public sealed record PaymentInput(int StudentId, DateOnly? PaidOn, string? Notes, IReadOnlyList<AllocationInput>? Allocations);

public sealed record VoidInput(string? Reason);

public sealed record AllocationView(int ChargeId, int GroupId, string GroupName, DateOnly Month, int AmountPiasters);

public sealed record PaymentView(
    int Id,
    int ReceiptNumber,
    int StudentId,
    string StudentName,
    int AmountPiasters,
    DateOnly PaidOn,
    string? Notes,
    string RecordedByName,
    DateTime CreatedAtUtc,
    bool IsVoided,
    DateTime? VoidedAtUtc,
    string? VoidedByName,
    string? VoidReason,
    IReadOnlyList<AllocationView> Allocations);

public sealed record PaymentListItem(
    int Id,
    int ReceiptNumber,
    int StudentId,
    string StudentName,
    int AmountPiasters,
    DateOnly PaidOn,
    string RecordedByName,
    bool IsVoided);

public sealed record PaymentQuery(
    int? StudentId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    bool IncludeVoided = true,
    int Page = 1,
    int PageSize = PaymentQuery.DefaultPageSize)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
}

/// <summary>A student's account.</summary>
/// <param name="DuePiasters">Unpaid amount of charges up to the current month.</param>
/// <param name="UpcomingPiasters">Unpaid amount of charges for later months (generated early).</param>
public sealed record StudentBalance(
    int StudentId,
    string StudentName,
    int NetPiasters,
    int PaidPiasters,
    int DuePiasters,
    int UpcomingPiasters,
    IReadOnlyList<ChargeView> Charges,
    IReadOnlyList<PaymentListItem> RecentPayments);

/// <summary>
/// Payments and their allocation to charges. Each operation is one SaveChanges (atomic). Two
/// payments racing for the same charge, or for the next receipt number, make the database refuse
/// one of them (row version / unique receipt index); that one is re-checked from scratch.
/// </summary>
public sealed class PaymentService(EduCoreDbContext db, CentreClock clock, AuditLog audit, BooksService books)
{
    public const int MaxAllocations = 50;
    public const int RecentPayments = 20;
    private const int Attempts = 3;

    public async Task<Result<PaymentView>> CreateAsync(PaymentInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);

        for (var attempt = 1; ; attempt++)
        {
            var (result, payment) = await TryCreateAsync(input, actor, cancellationToken);
            if (result is not null)
            {
                return result;
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return await GetAsync(payment!.Id, cancellationToken);
            }
            catch (Exception exception) when (DbErrors.IsRace(exception))
            {
                db.ChangeTracker.Clear();
                if (attempt == Attempts)
                {
                    return Result<PaymentView>.Conflict("allocations", ErrorCodes.Busy);
                }
            }
        }
    }

    private async Task<(Result<PaymentView>? Failure, Payment? Payment)> TryCreateAsync(
        PaymentInput input, Actor actor, CancellationToken cancellationToken)
    {
        var student = await db.Students.Where(s => s.Id == input.StudentId).Select(s => new { s.Id }).FirstOrDefaultAsync(cancellationToken);
        if (student is null)
        {
            return (Result<PaymentView>.Invalid("studentId", ErrorCodes.NotFound), null);
        }

        var errors = new ValidationErrors();
        var notes = Input.OptionalText(input.Notes, Payment.NotesMaxLength, "notes", errors);
        var paidOn = input.PaidOn ?? clock.Today;
        if (paidOn > clock.Today)
        {
            errors.Add("paidOn", ErrorCodes.InFuture);
        }
        else if (paidOn < Months.Earliest)
        {
            errors.Add("paidOn", ErrorCodes.OutOfRange);
        }
        else if (await books.IsClosedAsync(paidOn, cancellationToken))
        {
            errors.Add("paidOn", ErrorCodes.MonthClosed);
        }

        var allocations = input.Allocations ?? [];
        var charges = new Dictionary<int, MonthlyCharge>();
        if (allocations.Count == 0)
        {
            errors.Add("allocations", ErrorCodes.Required);
        }
        else if (allocations.Count > MaxAllocations)
        {
            errors.Add("allocations", ErrorCodes.TooMany);
        }
        else if (allocations.Select(a => a.ChargeId).Distinct().Count() != allocations.Count)
        {
            errors.Add("allocations", ErrorCodes.Duplicated);
        }
        else if (allocations.Any(a => a.AmountPiasters <= 0))
        {
            errors.Add("allocations", ErrorCodes.OutOfRange);
        }
        else
        {
            var ids = allocations.Select(a => a.ChargeId).ToList();
            charges = await db.MonthlyCharges.Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, cancellationToken);
            foreach (var allocation in allocations)
            {
                if (!charges.TryGetValue(allocation.ChargeId, out var charge))
                {
                    errors.Add("allocations", ErrorCodes.NotFound);
                }
                else if (charge.StudentId != student.Id)
                {
                    errors.Add("allocations", ErrorCodes.WrongStudent);
                }
                else if (allocation.AmountPiasters > charge.RemainingPiasters)
                {
                    errors.Add("allocations", ErrorCodes.ExceedsRemaining);
                }
            }
        }

        if (errors.Any)
        {
            return (Result<PaymentView>.Invalid(errors), null);
        }

        var lastReceipt = await db.Payments.MaxAsync(p => (int?)p.ReceiptNumber, cancellationToken) ?? 0;
        var payment = new Payment
        {
            StudentId = student.Id,
            ReceiptNumber = lastReceipt + 1,
            AmountPiasters = allocations.Sum(a => a.AmountPiasters),
            PaidOn = paidOn,
            Notes = notes,
            RecordedByUserId = actor.UserId,
            RecordedByName = Truncate(actor.Name),
        };
        foreach (var allocation in allocations)
        {
            charges[allocation.ChargeId].PaidPiasters += allocation.AmountPiasters;
            payment.Allocations.Add(new PaymentAllocation { ChargeId = allocation.ChargeId, AmountPiasters = allocation.AmountPiasters });
        }

        db.Payments.Add(payment);
        audit.Record(AuditActions.PaymentCreated, "payment", payment.ReceiptNumber,
            new { payment.StudentId, payment.AmountPiasters, payment.PaidOn });
        return (null, payment);
    }

    /// <summary>Cancels a payment (managers). It stays in the history; its charges become unpaid again.</summary>
    public async Task<Result<PaymentView>> VoidAsync(int id, VoidInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);

        for (var attempt = 1; ; attempt++)
        {
            var payment = await db.Payments.Include(p => p.Allocations).ThenInclude(a => a.Charge)
                .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
            if (payment is null)
            {
                return Result<PaymentView>.NotFound();
            }

            var errors = new ValidationErrors();
            var reason = Input.RequiredText(input.Reason, Payment.VoidReasonMaxLength, "reason", errors);
            if (errors.Any)
            {
                return Result<PaymentView>.Invalid(errors);
            }

            if (payment.IsVoided)
            {
                return Result<PaymentView>.Conflict("id", ErrorCodes.AlreadyVoided);
            }

            if (await books.IsClosedAsync(payment.PaidOn, cancellationToken))
            {
                return Result<PaymentView>.Conflict("id", ErrorCodes.MonthClosed);
            }

            payment.VoidedAtUtc = DateTime.UtcNow;
            payment.VoidedByUserId = actor.UserId;
            payment.VoidedByName = Truncate(actor.Name);
            payment.VoidReason = reason;
            foreach (var allocation in payment.Allocations)
            {
                allocation.Charge!.PaidPiasters -= allocation.AmountPiasters;
            }

            audit.Record(AuditActions.PaymentVoided, "payment", payment.ReceiptNumber,
                new { payment.StudentId, payment.AmountPiasters, Reason = reason });

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return await GetAsync(id, cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < Attempts)
            {
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateConcurrencyException)
            {
                return Result<PaymentView>.Conflict("id", ErrorCodes.Busy);
            }
        }
    }

    public async Task<Result<PaymentView>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var payment = await db.Payments.AsNoTracking()
            .Where(p => p.Id == id)
            .Select(p => new PaymentView(
                p.Id,
                p.ReceiptNumber,
                p.StudentId,
                p.Student!.FullName,
                p.AmountPiasters,
                p.PaidOn,
                p.Notes,
                p.RecordedByName,
                p.CreatedAtUtc,
                p.VoidedAtUtc != null,
                p.VoidedAtUtc,
                p.VoidedByName,
                p.VoidReason,
                p.Allocations
                    .OrderBy(a => a.Charge!.Month).ThenBy(a => a.Charge!.Group!.Name)
                    .Select(a => new AllocationView(a.ChargeId, a.Charge!.GroupId, a.Charge.Group!.Name, a.Charge.Month, a.AmountPiasters))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken);
        return payment is null ? Result<PaymentView>.NotFound() : Result<PaymentView>.Ok(payment);
    }

    public async Task<PagedResult<PaymentListItem>> ListAsync(PaymentQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = Math.Clamp(query.Page, 1, StudentQuery.MaxPage);
        var pageSize = Math.Clamp(query.PageSize, 1, PaymentQuery.MaxPageSize);

        var payments = db.Payments.AsNoTracking();
        if (query.StudentId is { } studentId)
        {
            payments = payments.Where(p => p.StudentId == studentId);
        }

        if (query.From is { } from)
        {
            payments = payments.Where(p => p.PaidOn >= from);
        }

        if (query.To is { } to)
        {
            payments = payments.Where(p => p.PaidOn <= to);
        }

        if (!query.IncludeVoided)
        {
            payments = payments.Where(p => p.VoidedAtUtc == null);
        }

        var total = await payments.CountAsync(cancellationToken);
        var items = await payments
            .OrderByDescending(p => p.ReceiptNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new PaymentListItem(p.Id, p.ReceiptNumber, p.StudentId, p.Student!.FullName, p.AmountPiasters, p.PaidOn, p.RecordedByName, p.VoidedAtUtc != null))
            .ToListAsync(cancellationToken);
        return new PagedResult<PaymentListItem>(items, total, page, pageSize);
    }

    /// <summary>All of a student's charges with what is left, and their latest payments.</summary>
    public async Task<Result<StudentBalance>> BalanceAsync(int studentId, CancellationToken cancellationToken = default)
    {
        var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId).Select(s => new { s.Id, s.FullName }).FirstOrDefaultAsync(cancellationToken);
        if (student is null)
        {
            return Result<StudentBalance>.NotFound();
        }

        var charges = await db.MonthlyCharges.AsNoTracking()
            .Where(c => c.StudentId == studentId)
            .OrderByDescending(c => c.Month).ThenBy(c => c.Group!.Name)
            .Select(c => new ChargeView(
                c.Id, c.StudentId, c.Student!.FullName, c.GroupId, c.Group!.Name, c.Month, c.AmountPiasters, c.DiscountPiasters,
                c.DiscountReason, c.AmountPiasters - c.DiscountPiasters, c.PaidPiasters, c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters))
            .ToListAsync(cancellationToken);
        var payments = (await ListAsync(new PaymentQuery(StudentId: studentId, PageSize: RecentPayments), cancellationToken)).Items;

        var currentMonth = Months.Start(clock.Today);
        return Result<StudentBalance>.Ok(new StudentBalance(
            student.Id,
            student.FullName,
            charges.Sum(c => c.NetPiasters),
            charges.Sum(c => c.PaidPiasters),
            charges.Where(c => c.Month <= currentMonth).Sum(c => c.RemainingPiasters),
            charges.Where(c => c.Month > currentMonth).Sum(c => c.RemainingPiasters),
            charges,
            payments));
    }

    private static string Truncate(string name) =>
        name.Length <= Payment.UserNameMaxLength ? name : name[..Payment.UserNameMaxLength];
}
