using System.Globalization;
using EduCore.Infrastructure.Limits;
using EduCore.Domain.Billing;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Billing;

public sealed record AllocationInput(int ChargeId, int AmountPiasters);

/// <param name="Method">Cash when not given.</param>
/// <param name="Reference">A transfer or wallet reference; kept only for methods other than cash.</param>
public sealed record PaymentInput(
    int StudentId,
    DateOnly? PaidOn,
    string? Notes,
    IReadOnlyList<AllocationInput>? Allocations,
    PaymentMethod? Method = null,
    string? Reference = null);

public sealed record VoidInput(string? Reason);

/// <param name="ChargeId">Which of the payment's charges the money comes off.</param>
/// <param name="RefundedOn">Today when not given.</param>
/// <param name="Method">Cash when not given.</param>
/// <param name="DiscountRemainder">Write off whatever is then left of the charge as a discount, so nothing is owed for it.</param>
public sealed record RefundInput(
    int ChargeId,
    int AmountPiasters,
    DateOnly? RefundedOn,
    string? Reason,
    PaymentMethod? Method = null,
    bool DiscountRemainder = false);

/// <param name="RefundedPiasters">Given back so far out of this amount.</param>
/// <param name="ChargeRemainingPiasters">What the charge still owes now.</param>
public sealed record AllocationView(
    int ChargeId, int GroupId, string GroupName, DateOnly Month, int AmountPiasters, int RefundedPiasters, int ChargeRemainingPiasters);

public sealed record RefundView(
    int Id,
    int ChargeId,
    string GroupName,
    DateOnly Month,
    int AmountPiasters,
    DateOnly RefundedOn,
    PaymentMethod Method,
    string Reason,
    string RecordedByName,
    DateTime CreatedAtUtc);

public sealed record PaymentView(
    int Id,
    int ReceiptNumber,
    int StudentId,
    string StudentName,
    int AmountPiasters,
    DateOnly PaidOn,
    PaymentMethod Method,
    string? Reference,
    string? Notes,
    string RecordedByName,
    DateTime CreatedAtUtc,
    bool IsVoided,
    DateTime? VoidedAtUtc,
    string? VoidedByName,
    string? VoidReason,
    IReadOnlyList<AllocationView> Allocations,
    int RefundedPiasters,
    IReadOnlyList<RefundView> Refunds);

public sealed record PaymentListItem(
    int Id,
    int ReceiptNumber,
    int StudentId,
    string StudentName,
    int AmountPiasters,
    DateOnly PaidOn,
    PaymentMethod Method,
    string RecordedByName,
    bool IsVoided,
    int RefundedPiasters);

public sealed record PaymentQuery(
    int? StudentId = null,
    DateOnly? From = null,
    DateOnly? To = null,
    bool IncludeVoided = true,
    int Page = 1,
    int PageSize = PaymentQuery.DefaultPageSize,
    string? Search = null,
    int? RecordedBy = null,
    PaymentMethod? Method = null)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
}

/// <summary>Someone who received payments in the chosen period, for the list's filter.</summary>
public sealed record PaymentRecorder(int UserId, string Name);

/// <param name="AmountPiasters">Received over every matching payment, voided ones never counted.</param>
/// <param name="Recorders">Who received payments in the period, whatever the other filters.</param>
/// <param name="RefundedPiasters">Given back out of those payments, whenever it was given back.</param>
public sealed record PaymentPage(
    IReadOnlyList<PaymentListItem> Items,
    int Total,
    int Page,
    int PageSize,
    long AmountPiasters,
    IReadOnlyList<PaymentRecorder> Recorders,
    long RefundedPiasters);

/// <summary>A student's account.</summary>
/// <param name="DuePiasters">Unpaid amount of charges up to the current month.</param>
/// <param name="UpcomingPiasters">Unpaid amount of charges for later months (generated early).</param>
/// <param name="Siblings">
/// Other students with the same guardian phone (at most <see cref="PaymentService.MaxSiblings"/>,
/// active first), each with what they owe up to the current month.
/// </param>
/// <param name="MoreSiblings">More students share the guardian phone than are listed.</param>
/// <param name="FamilyDuePiasters">What the student and the listed siblings owe together.</param>
/// <param name="SiblingDiscount">How the centre's siblings discount sees the student; null when there is no rule.</param>
public sealed record StudentBalance(
    int StudentId,
    string StudentName,
    int NetPiasters,
    int PaidPiasters,
    int DuePiasters,
    int UpcomingPiasters,
    IReadOnlyList<ChargeView> Charges,
    IReadOnlyList<PaymentListItem> RecentPayments,
    IReadOnlyList<SiblingBalance> Siblings,
    bool MoreSiblings,
    int FamilyDuePiasters,
    SiblingDiscountNotice? SiblingDiscount);

/// <summary>A student sharing the guardian phone, and what they owe up to the current month.</summary>
public sealed record SiblingBalance(int StudentId, string FullName, bool IsActive, int DuePiasters);

/// <summary>A charge still owed (up to the current month) on a family statement.</summary>
public sealed record StatementLine(int ChargeId, string GroupName, DateOnly Month, int NetPiasters, int PaidPiasters, int RemainingPiasters);

public sealed record FamilyMember(int StudentId, string FullName, bool IsActive, IReadOnlyList<StatementLine> Lines, int DuePiasters);

/// <summary>
/// What a family owes up to the current month, to print for the guardian: the student first,
/// then the siblings sharing the guardian phone (as on the balance), oldest charges first.
/// </summary>
public sealed record FamilyStatement(
    DateOnly Date,
    DateOnly Month,
    string? GuardianName,
    string? GuardianPhone,
    IReadOnlyList<FamilyMember> Members,
    bool MoreSiblings,
    int DuePiasters);

/// <summary>
/// Payments and their allocation to charges. Each operation is one SaveChanges (atomic). The next
/// receipt number is taken under the centre's receipts lock, so payments made at the same moment
/// wait their turn instead of racing for it. Two payments for the same charge make the database
/// refuse one of them (row version); that one is re-checked from scratch.
/// </summary>
public sealed class PaymentService(EduCoreDbContext db, CentreClock clock, AuditLog audit, BooksService books, CentreLocks locks, LimitService limits, SiblingDiscountService siblingDiscounts)
{
    public const int MaxAllocations = 50;
    public const int RecentPayments = 20;
    public const int MaxSiblings = 10;
    private const int Attempts = 3;

    public async Task<Result<PaymentView>> CreateAsync(PaymentInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await books.WriteAsync("allocations", async ct =>
                {
                    var (result, payment) = await TryCreateAsync(input, actor, ct);
                    if (result is not null)
                    {
                        return result;
                    }

                    await db.SaveChangesAsync(ct);
                    db.ChangeTracker.Clear();
                    return await GetAsync(payment!.Id, ct);
                }, cancellationToken);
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
        var method = input.Method ?? PaymentMethod.Cash;
        if (!Enum.IsDefined(method))
        {
            errors.Add("method", ErrorCodes.OutOfRange);
        }

        // Cash has no reference; one typed before switching back to cash is dropped.
        var reference = method == PaymentMethod.Cash
            ? null
            : Input.OptionalText(input.Reference, Payment.ReferenceMaxLength, "reference", errors);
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

        if (await limits.RefusalAsync(LimitKeys.Payments, 1, cancellationToken) is { } refusal)
        {
            return (Result<PaymentView>.LimitReached(refusal), null);
        }

        // Held until the payment is saved: the next one reads the number after this one.
        if (!await locks.HoldAsync(CentreLocks.Receipts, exclusive: true, cancellationToken))
        {
            return (Result<PaymentView>.Conflict("allocations", ErrorCodes.Busy), null);
        }

        var lastReceipt = await db.Payments.MaxAsync(p => (int?)p.ReceiptNumber, cancellationToken) ?? 0;
        var payment = new Payment
        {
            StudentId = student.Id,
            ReceiptNumber = lastReceipt + 1,
            AmountPiasters = allocations.Sum(a => a.AmountPiasters),
            PaidOn = paidOn,
            Method = method,
            Reference = reference,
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
            new { payment.StudentId, payment.AmountPiasters, payment.PaidOn, payment.Method, payment.Reference });
        return (null, payment);
    }

    /// <summary>Cancels a payment (managers). It stays in the history; its charges become unpaid again.</summary>
    public async Task<Result<PaymentView>> VoidAsync(int id, VoidInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await books.WriteAsync("id", ct => VoidLockedAsync(id, input, actor, ct), cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < Attempts)
            {
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return Result<PaymentView>.Conflict("id", ErrorCodes.Busy);
            }
        }
    }

    private async Task<Result<PaymentView>> VoidLockedAsync(int id, VoidInput input, Actor actor, CancellationToken cancellationToken)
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

        // Read after the charges: a refund saved since then changed one of them, and this save fails.
        if (await db.Refunds.AnyAsync(r => r.PaymentId == id, cancellationToken))
        {
            return Result<PaymentView>.Conflict("id", ErrorCodes.HasRefunds);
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
            new { payment.StudentId, payment.AmountPiasters, payment.Method, Reason = reason });

        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>
    /// Gives back part (or all) of what a payment put on one of its charges (managers). The payment
    /// keeps its amount; the money goes out on the refund's own date, and the charge is unpaid by
    /// that much again unless what is left of it is written off as a discount.
    /// </summary>
    public async Task<Result<PaymentView>> RefundAsync(int id, RefundInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await books.WriteAsync("id", ct => RefundLockedAsync(id, input, actor, ct), cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < Attempts)
            {
                // Another refund, void or payment changed the charge meanwhile; check again.
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                return Result<PaymentView>.Conflict("id", ErrorCodes.Busy);
            }
        }
    }

    private async Task<Result<PaymentView>> RefundLockedAsync(int id, RefundInput input, Actor actor, CancellationToken cancellationToken)
    {
        // The charge is read before the refunds of it: one saved in between changed the charge, so this save fails.
        var payment = await db.Payments.Include(p => p.Allocations).ThenInclude(a => a.Charge)
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (payment is null)
        {
            return Result<PaymentView>.NotFound();
        }

        if (payment.IsVoided)
        {
            return Result<PaymentView>.Conflict("id", ErrorCodes.AlreadyVoided);
        }

        var errors = new ValidationErrors();
        var reason = Input.RequiredText(input.Reason, Refund.ReasonMaxLength, "reason", errors);
        var method = input.Method ?? PaymentMethod.Cash;
        if (!Enum.IsDefined(method))
        {
            errors.Add("method", ErrorCodes.OutOfRange);
        }

        var refundedOn = input.RefundedOn ?? clock.Today;
        if (refundedOn > clock.Today)
        {
            errors.Add("refundedOn", ErrorCodes.InFuture);
        }
        else if (refundedOn < payment.PaidOn)
        {
            errors.Add("refundedOn", ErrorCodes.BeforePayment);
        }
        else if (await books.IsClosedAsync(refundedOn, cancellationToken))
        {
            errors.Add("refundedOn", ErrorCodes.MonthClosed);
        }

        var allocation = payment.Allocations.FirstOrDefault(a => a.ChargeId == input.ChargeId);
        if (allocation is null)
        {
            errors.Add("chargeId", ErrorCodes.NotFound);
        }
        else if (input.AmountPiasters <= 0)
        {
            errors.Add("amountPiasters", ErrorCodes.OutOfRange);
        }
        else
        {
            var refunded = await db.Refunds.Where(r => r.PaymentId == id && r.ChargeId == input.ChargeId)
                .SumAsync(r => (int?)r.AmountPiasters, cancellationToken) ?? 0;
            if (input.AmountPiasters > allocation.AmountPiasters - refunded)
            {
                errors.Add("amountPiasters", ErrorCodes.ExceedsPaid);
            }
        }

        // The same rule as any discount: a closed month's charges keep theirs.
        if (input.DiscountRemainder && allocation is not null && await books.IsClosedAsync(allocation.Charge!.Month, cancellationToken))
        {
            errors.Add("discountRemainder", ErrorCodes.MonthClosed);
        }

        if (errors.Any)
        {
            return Result<PaymentView>.Invalid(errors);
        }

        var charge = allocation!.Charge!;
        charge.PaidPiasters -= input.AmountPiasters;
        db.Refunds.Add(new Refund
        {
            PaymentId = id,
            ChargeId = charge.Id,
            AmountPiasters = input.AmountPiasters,
            RefundedOn = refundedOn,
            Method = method,
            Reason = reason,
            RecordedByUserId = actor.UserId,
            RecordedByName = Truncate(actor.Name),
        });
        audit.Record(AuditActions.PaymentRefunded, "payment", payment.ReceiptNumber,
            new { payment.StudentId, input.AmountPiasters, RefundedOn = refundedOn, Method = method, Month = Months.Format(charge.Month), Reason = reason });

        if (input.DiscountRemainder)
        {
            charge.DiscountPiasters += charge.RemainingPiasters;
            charge.DiscountReason ??= reason;
            audit.Record(AuditActions.ChargeDiscountSet, "charge", charge.Id,
                new { charge.StudentId, charge.GroupId, Month = Months.Format(charge.Month), charge.DiscountPiasters, Reason = charge.DiscountReason });
        }

        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return await GetAsync(id, cancellationToken);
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
                p.Method,
                p.Reference,
                p.Notes,
                p.RecordedByName,
                p.CreatedAtUtc,
                p.VoidedAtUtc != null,
                p.VoidedAtUtc,
                p.VoidedByName,
                p.VoidReason,
                p.Allocations
                    .OrderBy(a => a.Charge!.Month).ThenBy(a => a.Charge!.Group!.Name)
                    .Select(a => new AllocationView(
                        a.ChargeId, a.Charge!.GroupId, a.Charge.Group!.Name, a.Charge.Month, a.AmountPiasters,
                        p.Refunds.Where(r => r.ChargeId == a.ChargeId).Sum(r => (int?)r.AmountPiasters) ?? 0,
                        a.Charge.AmountPiasters - a.Charge.DiscountPiasters - a.Charge.PaidPiasters))
                    .ToList(),
                p.Refunds.Sum(r => (int?)r.AmountPiasters) ?? 0,
                p.Refunds
                    .OrderBy(r => r.RefundedOn).ThenBy(r => r.Id)
                    .Select(r => new RefundView(
                        r.Id, r.ChargeId, r.Charge!.Group!.Name, r.Charge.Month, r.AmountPiasters, r.RefundedOn, r.Method, r.Reason, r.RecordedByName, r.CreatedAtUtc))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken);
        return payment is null ? Result<PaymentView>.NotFound() : Result<PaymentView>.Ok(payment);
    }

    public Task<PaymentPage> ListAsync(PaymentQuery query, CancellationToken cancellationToken = default) =>
        ListAsync(query, PaymentQuery.MaxPageSize, cancellationToken);

    /// <summary>The list's query with every matching row on one page (up to the export cap; Total tells if more matched).</summary>
    public Task<PaymentPage> ListAllAsync(PaymentQuery query, CancellationToken cancellationToken = default) =>
        ListAsync(query with { Page = 1, PageSize = ExportLimits.MaxRows }, ExportLimits.MaxRows, cancellationToken);

    private async Task<PaymentPage> ListAsync(PaymentQuery query, int maxPageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = Math.Clamp(query.Page, 1, StudentQuery.MaxPage);
        var pageSize = Math.Clamp(query.PageSize, 1, maxPageSize);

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

        // The newest name each person received under (a renamed account shows once).
        var recorders = await payments
            .GroupBy(p => p.RecordedByUserId)
            .Select(g => new PaymentRecorder(g.Key, g.OrderByDescending(p => p.Id).Select(p => p.RecordedByName).First()))
            .ToListAsync(cancellationToken);

        if (query.RecordedBy is { } recordedBy)
        {
            payments = payments.Where(p => p.RecordedByUserId == recordedBy);
        }

        if (query.Method is { } method)
        {
            payments = payments.Where(p => p.Method == method);
        }

        payments = await SearchAsync(payments, query.Search, cancellationToken);

        var amount = await payments.Where(p => p.VoidedAtUtc == null).SumAsync(p => (long?)p.AmountPiasters, cancellationToken) ?? 0;
        // A refunded payment is never voided, so every refund of the matching payments counts.
        var refunded = await payments.SelectMany(p => p.Refunds).SumAsync(r => (long?)r.AmountPiasters, cancellationToken) ?? 0;
        if (!query.IncludeVoided)
        {
            payments = payments.Where(p => p.VoidedAtUtc == null);
        }

        var total = await payments.CountAsync(cancellationToken);
        var items = await payments
            .OrderByDescending(p => p.ReceiptNumber)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(p => new PaymentListItem(p.Id, p.ReceiptNumber, p.StudentId, p.Student!.FullName, p.AmountPiasters, p.PaidOn, p.Method, p.RecordedByName, p.VoidedAtUtc != null,
                p.Refunds.Sum(r => (int?)r.AmountPiasters) ?? 0))
            .ToListAsync(cancellationToken);
        return new PaymentPage(items, total, page, pageSize, amount, [.. recorders.OrderBy(r => r.Name, StringComparer.Ordinal)], refunded);
    }

    /// <summary>
    /// A receipt number finds that receipt; other digits (any part of a phone, spaced or with +20)
    /// search the student's and the guardian's phone; anything else the student's name.
    /// </summary>
    private static async Task<IQueryable<Payment>> SearchAsync(IQueryable<Payment> payments, string? text, CancellationToken cancellationToken)
    {
        var search = text?.Trim();
        if (string.IsNullOrEmpty(search))
        {
            return payments;
        }

        search = search.Length > StudentQuery.MaxSearchLength ? search[..StudentQuery.MaxSearchLength] : search;
        var phone = LoginIdentifier.PhoneSearchDigits(search);
        if (phone is null)
        {
            var namePattern = $"%{StudentService.EscapeLike(search)}%";
            return payments.Where(p => EF.Functions.Like(p.Student!.FullName, namePattern, "\\"));
        }

        if (search.All(char.IsDigit) && int.TryParse(phone, NumberStyles.None, CultureInfo.InvariantCulture, out var receipt) && receipt > 0)
        {
            var receipts = payments.Where(p => p.ReceiptNumber == receipt);
            if (await receipts.AnyAsync(cancellationToken))
            {
                return receipts;
            }
        }

        var phonePattern = $"%{phone}%";
        return payments.Where(p => EF.Functions.Like(p.Student!.Phone!, phonePattern) || EF.Functions.Like(p.Student!.GuardianPhone!, phonePattern));
    }

    /// <summary>All of a student's charges with what is left, and their latest payments.</summary>
    public async Task<Result<StudentBalance>> BalanceAsync(int studentId, CancellationToken cancellationToken = default)
    {
        var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId)
            .Select(s => new { s.Id, s.FullName, s.GuardianPhone })
            .FirstOrDefaultAsync(cancellationToken);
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
        List<SiblingBalance> siblings = [];
        if (student.GuardianPhone is { } guardianPhone)
        {
            siblings = await Siblings(studentId, guardianPhone)
                .Select(s => new SiblingBalance(
                    s.Id,
                    s.FullName,
                    s.IsActive,
                    db.MonthlyCharges
                        .Where(c => c.StudentId == s.Id && c.Month <= currentMonth)
                        .Sum(c => (int?)(c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters)) ?? 0))
                .ToListAsync(cancellationToken);
        }

        var more = siblings.Count > MaxSiblings;
        if (more)
        {
            siblings.RemoveAt(MaxSiblings);
        }

        var due = charges.Where(c => c.Month <= currentMonth).Sum(c => c.RemainingPiasters);
        return Result<StudentBalance>.Ok(new StudentBalance(
            student.Id,
            student.FullName,
            charges.Sum(c => c.NetPiasters),
            charges.Sum(c => c.PaidPiasters),
            due,
            charges.Where(c => c.Month > currentMonth).Sum(c => c.RemainingPiasters),
            charges,
            payments,
            siblings,
            more,
            due + siblings.Sum(s => s.DuePiasters),
            await siblingDiscounts.NoticeAsync(studentId, cancellationToken)));
    }

    public async Task<Result<FamilyStatement>> FamilyStatementAsync(int studentId, CancellationToken cancellationToken = default)
    {
        var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId)
            .Select(s => new { s.Id, s.FullName, s.IsActive, s.GuardianName, s.GuardianPhone })
            .FirstOrDefaultAsync(cancellationToken);
        if (student is null)
        {
            return Result<FamilyStatement>.NotFound();
        }

        var members = new List<(int Id, string FullName, bool IsActive)> { (student.Id, student.FullName, student.IsActive) };
        var more = false;
        if (student.GuardianPhone is { } guardianPhone)
        {
            var siblings = await Siblings(studentId, guardianPhone)
                .Select(s => new { s.Id, s.FullName, s.IsActive })
                .ToListAsync(cancellationToken);
            more = siblings.Count > MaxSiblings;
            members.AddRange(siblings.Take(MaxSiblings).Select(s => (s.Id, s.FullName, s.IsActive)));
        }

        var currentMonth = Months.Start(clock.Today);
        var ids = members.Select(m => m.Id).ToList();
        var lines = (await db.MonthlyCharges.AsNoTracking()
                .Where(c => ids.Contains(c.StudentId) && c.Month <= currentMonth && c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters > 0)
                .OrderBy(c => c.Month).ThenBy(c => c.Group!.Name).ThenBy(c => c.Id)
                .Select(c => new
                {
                    c.StudentId,
                    Line = new StatementLine(
                        c.Id, c.Group!.Name, c.Month, c.AmountPiasters - c.DiscountPiasters, c.PaidPiasters, c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters),
                })
                .ToListAsync(cancellationToken))
            .ToLookup(x => x.StudentId, x => x.Line);

        var family = members
            .Select(m => new FamilyMember(m.Id, m.FullName, m.IsActive, [.. lines[m.Id]], lines[m.Id].Sum(l => l.RemainingPiasters)))
            .ToList();
        return Result<FamilyStatement>.Ok(new FamilyStatement(
            clock.Today, currentMonth, student.GuardianName, student.GuardianPhone, family, more, family.Sum(m => m.DuePiasters)));
    }

    /// <summary>
    /// The other students with the same guardian phone, active first then by name, one more than
    /// <see cref="MaxSiblings"/> so callers can tell there are more. Phones are stored normalised,
    /// so the same number always compares equal.
    /// </summary>
    private IQueryable<Domain.Students.Student> Siblings(int studentId, string guardianPhone) =>
        db.Students.AsNoTracking()
            .Where(s => s.GuardianPhone == guardianPhone && s.Id != studentId)
            .OrderByDescending(s => s.IsActive).ThenBy(s => s.FullName).ThenBy(s => s.Id)
            .Take(MaxSiblings + 1);

    private static string Truncate(string name) =>
        name.Length <= Payment.UserNameMaxLength ? name : name[..Payment.UserNameMaxLength];
}
