using EduCore.Domain.Billing;
using EduCore.Domain.Centres;
using EduCore.Domain.PlatformBilling;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Platform;

/// <summary>Where a centre stands with the platform today.</summary>
public enum SubscriptionState
{
    /// <summary>No period recorded.</summary>
    None = 0,

    /// <summary>Covered today, for more than <see cref="PlatformBillingService.EndingSoonDays"/> days.</summary>
    Active = 1,

    /// <summary>Covered today, ending within <see cref="PlatformBillingService.EndingSoonDays"/> days.</summary>
    EndingSoon = 2,

    /// <summary>The last period has ended.</summary>
    Expired = 3,

    /// <summary>Not covered today, but a period starts later.</summary>
    Upcoming = 4,
}

/// <summary>
/// One centre on the billing page. <see cref="CoveredUntil"/> runs through periods that follow
/// each other without a gap; <see cref="DaysLeft"/> counts from today to it (negative once
/// expired). <see cref="OwedPiasters"/> is every period started so far less every payment; below
/// zero the centre has paid ahead.
/// </summary>
public sealed record CentreBillingRow(
    int CentreId,
    string Slug,
    string Name,
    CentreStatus Status,
    string PlanCode,
    SubscriptionState State,
    string? PeriodPlanCode,
    int? PeriodPricePiasters,
    DateOnly? CoveredUntil,
    int? DaysLeft,
    int OwedPiasters,
    DateOnly? LastPaymentOn,
    int? LastPaymentPiasters);

/// <summary>The billing page: every centre, what came in this month and what renews soon.</summary>
public sealed record BillingOverview(
    DateOnly Today,
    int ReceivedThisMonthPiasters,
    int RenewalsDue,
    int RenewalsDuePiasters,
    IReadOnlyList<CentreBillingRow> Centres);

public sealed record SubscriptionView(
    int Id,
    int PlanId,
    string PlanCode,
    int PricePiasters,
    DateOnly StartsOn,
    DateOnly EndsOn,
    string? Notes);

public sealed record CentrePaymentView(
    int Id,
    int AmountPiasters,
    DateOnly PaidOn,
    PaymentMethod Method,
    string? Reference,
    string? Notes,
    string RecordedByName);

/// <param name="Renewal">The next period to offer; null while the centre has none to repeat.</param>
public sealed record CentreBilling(
    CentreBillingRow Summary, RenewalOffer? Renewal, IReadOnlyList<SubscriptionView> Periods, IReadOnlyList<CentrePaymentView> Payments);

public sealed record SubscriptionInput(int? PlanId, int? PricePiasters, DateOnly? StartsOn, DateOnly? EndsOn, string? Notes);

public sealed record CentrePaymentInput(int? AmountPiasters, DateOnly? PaidOn, PaymentMethod? Method, string? Reference, string? Notes);

/// <summary>
/// What the platform bills each centre: subscription periods and the payments against them.
/// Platform administration only; nothing here is ever shown to a centre, and nothing is
/// suspended automatically. Every change is recorded in the centre's platform trail.
/// </summary>
public sealed partial class PlatformBillingService(EduCoreDbContext db, CentreClock clock, AuditLog audit, CentreLocks locks)
{
    /// <summary>A period ending within this many days is flagged.</summary>
    public const int EndingSoonDays = 14;

    /// <summary>Renewals counted on the billing page: periods ending within this many days.</summary>
    public const int RenewalDays = 30;

    private static readonly DateOnly Earliest = new(2020, 1, 1);
    private static readonly DateOnly Latest = new(2100, 12, 31);

    private sealed record PeriodData(int CentreId, int Id, int PlanId, string PlanCode, int PricePiasters, DateOnly StartsOn, DateOnly EndsOn, string? Notes);

    private sealed record PaymentData(int CentreId, int AmountPiasters, DateOnly PaidOn);

    /// <summary>What the centre's periods cover today. <see cref="Anchor"/> is the period in force, or else the nearest.</summary>
    private sealed record Cover(SubscriptionState State, PeriodData? Anchor, DateOnly? Until, int? DaysLeft);

    public async Task<BillingOverview> OverviewAsync(CancellationToken cancellationToken = default)
    {
        var today = clock.Today;
        var centres = await db.Centres.AsNoTracking()
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Slug, c.Name, c.Status, PlanCode = c.Plan!.Code })
            .ToListAsync(cancellationToken);
        var periods = (await PeriodsQuery(null).ToListAsync(cancellationToken)).ToLookup(p => p.CentreId);
        var payments = (await db.CentrePayments.AsNoTracking()
                .Select(p => new PaymentData(p.CentreId, p.AmountPiasters, p.PaidOn))
                .ToListAsync(cancellationToken))
            .ToLookup(p => p.CentreId);

        var rows = centres
            .Select(c => Row(c.Id, c.Slug, c.Name, c.Status, c.PlanCode, [.. periods[c.Id]], [.. payments[c.Id]], today))
            .ToList();
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var received = payments.SelectMany(p => p).Where(p => p.PaidOn >= monthStart && p.PaidOn <= today).Sum(p => p.AmountPiasters);
        var renewals = rows.Where(r => r.State is SubscriptionState.Active or SubscriptionState.EndingSoon && r.DaysLeft <= RenewalDays).ToList();
        return new BillingOverview(today, received, renewals.Count, renewals.Sum(r => r.PeriodPricePiasters ?? 0), rows);
    }

    public async Task<Result<CentreBilling>> ForCentreAsync(int centreId, CancellationToken cancellationToken = default)
    {
        var centre = await db.Centres.AsNoTracking().Where(c => c.Id == centreId)
            .Select(c => new { c.Id, c.Slug, c.Name, c.Status, PlanCode = c.Plan!.Code })
            .FirstOrDefaultAsync(cancellationToken);
        if (centre is null)
        {
            return Result<CentreBilling>.NotFound();
        }

        var periods = await PeriodsQuery(centreId).ToListAsync(cancellationToken);
        var payments = await db.CentrePayments.AsNoTracking()
            .Where(p => p.CentreId == centreId)
            .OrderByDescending(p => p.PaidOn).ThenByDescending(p => p.Id)
            .Select(p => new CentrePaymentView(p.Id, p.AmountPiasters, p.PaidOn, p.Method, p.Reference, p.Notes, p.RecordedByName))
            .ToListAsync(cancellationToken);
        var summary = Row(
            centre.Id, centre.Slug, centre.Name, centre.Status, centre.PlanCode, periods,
            [.. payments.Select(p => new PaymentData(centreId, p.AmountPiasters, p.PaidOn))], clock.Today);
        return Result<CentreBilling>.Ok(new CentreBilling(
            summary,
            RenewalOf(periods),
            [.. periods.OrderByDescending(p => p.StartsOn).Select(p => new SubscriptionView(p.Id, p.PlanId, p.PlanCode, p.PricePiasters, p.StartsOn, p.EndsOn, p.Notes))],
            payments));
    }

    public async Task<Result<CentreBilling>> AddPeriodAsync(int centreId, SubscriptionInput input, CancellationToken cancellationToken = default) =>
        await SavePeriodAsync(centreId, null, input, cancellationToken);

    public async Task<Result<CentreBilling>> UpdatePeriodAsync(int centreId, int periodId, SubscriptionInput input, CancellationToken cancellationToken = default) =>
        await SavePeriodAsync(centreId, periodId, input, cancellationToken);

    public async Task<Result<CentreBilling>> RemovePeriodAsync(int centreId, int periodId, CancellationToken cancellationToken = default)
    {
        var period = await db.CentreSubscriptions.Include(s => s.Plan)
            .FirstOrDefaultAsync(s => s.Id == periodId && s.CentreId == centreId, cancellationToken);
        if (period is null)
        {
            return Result<CentreBilling>.NotFound();
        }

        db.CentreSubscriptions.Remove(period);
        audit.RecordFor(centreId, AuditActions.BillingPeriodRemoved, "subscription", period.Id, PeriodDetails(period));
        await db.SaveChangesAsync(cancellationToken);
        return await ForCentreAsync(centreId, cancellationToken);
    }

    public async Task<Result<CentreBilling>> AddPaymentAsync(int centreId, CentrePaymentInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);
        var errors = new ValidationErrors();
        if (input.AmountPiasters is not { } amount)
        {
            errors.Add("amountPiasters", ErrorCodes.Required);
        }
        else if (amount is <= 0 or > CentreSubscription.MaxPricePiasters)
        {
            errors.Add("amountPiasters", ErrorCodes.OutOfRange);
        }

        if (input.PaidOn is not { } paidOn)
        {
            errors.Add("paidOn", ErrorCodes.Required);
        }
        else if (paidOn > clock.Today)
        {
            errors.Add("paidOn", ErrorCodes.InFuture);
        }
        else if (paidOn < Earliest)
        {
            errors.Add("paidOn", ErrorCodes.OutOfRange);
        }

        var method = input.Method ?? PaymentMethod.Cash;
        if (!Enum.IsDefined(method))
        {
            errors.Add("method", ErrorCodes.OutOfRange);
        }

        var reference = method == PaymentMethod.Cash
            ? null
            : Input.OptionalText(input.Reference, CentrePayment.ReferenceMaxLength, "reference", errors);
        var notes = Input.OptionalText(input.Notes, CentrePayment.NotesMaxLength, "notes", errors);
        if (errors.Any)
        {
            return Result<CentreBilling>.Invalid(errors);
        }

        if (!await db.Centres.AnyAsync(c => c.Id == centreId, cancellationToken))
        {
            return Result<CentreBilling>.NotFound();
        }

        var name = actor.Name.Length <= CentrePayment.RecordedByNameMaxLength ? actor.Name : actor.Name[..CentrePayment.RecordedByNameMaxLength];
        await audit.AddForAsync(
            centreId,
            () => new CentrePayment
            {
                CentreId = centreId,
                AmountPiasters = input.AmountPiasters!.Value,
                PaidOn = input.PaidOn!.Value,
                Method = method,
                Reference = reference,
                Notes = notes,
                RecordedByUserId = actor.UserId,
                RecordedByName = name,
                CreatedAtUtc = DateTime.UtcNow,
            },
            AuditActions.BillingPaymentAdded,
            "centre_payment",
            p => p.Id,
            PaymentDetails,
            cancellationToken);
        return await ForCentreAsync(centreId, cancellationToken);
    }

    public async Task<Result<CentreBilling>> RemovePaymentAsync(int centreId, int paymentId, CancellationToken cancellationToken = default)
    {
        var payment = await db.CentrePayments.FirstOrDefaultAsync(p => p.Id == paymentId && p.CentreId == centreId, cancellationToken);
        if (payment is null)
        {
            return Result<CentreBilling>.NotFound();
        }

        db.CentrePayments.Remove(payment);
        audit.RecordFor(centreId, AuditActions.BillingPaymentRemoved, "centre_payment", payment.Id, PaymentDetails(payment));
        await db.SaveChangesAsync(cancellationToken);
        return await ForCentreAsync(centreId, cancellationToken);
    }

    /// <summary>The state every page shows (billing page, subscription tab, centres list), from the periods alone.</summary>
    private static Cover CoverOf(IReadOnlyList<PeriodData> periods, DateOnly today)
    {
        var ordered = periods.OrderBy(p => p.StartsOn).ToList();
        var current = ordered.LastOrDefault(p => p.StartsOn <= today && p.EndsOn >= today);
        var next = ordered.FirstOrDefault(p => p.StartsOn > today);
        var anchor = current ?? next ?? ordered.LastOrDefault();
        DateOnly? until = null;
        if (anchor is not null)
        {
            var end = anchor.EndsOn;
            // Periods that follow on without a gap extend the cover.
            foreach (var p in ordered.Where(p => p.StartsOn > anchor.StartsOn))
            {
                if (p.StartsOn > end.AddDays(1))
                {
                    break;
                }

                end = p.EndsOn > end ? p.EndsOn : end;
            }

            until = end;
        }

        int? daysLeft = until is { } u ? u.DayNumber - today.DayNumber : null;
        var state = anchor is null ? SubscriptionState.None
            : current is not null ? (daysLeft <= EndingSoonDays ? SubscriptionState.EndingSoon : SubscriptionState.Active)
            : next is not null ? SubscriptionState.Upcoming
            : SubscriptionState.Expired;
        return new Cover(state, anchor, until, daysLeft);
    }

    /// <summary>Where a centre stands today, from its periods and payments.</summary>
    private static CentreBillingRow Row(
        int id, string slug, string name, CentreStatus status, string planCode,
        IReadOnlyList<PeriodData> periods, IReadOnlyList<PaymentData> payments, DateOnly today)
    {
        var cover = CoverOf(periods, today);
        var started = periods.Where(p => p.StartsOn <= today).Sum(p => (long)p.PricePiasters);
        var paid = payments.Sum(p => (long)p.AmountPiasters);
        var last = payments.OrderByDescending(p => p.PaidOn).FirstOrDefault();
        return new CentreBillingRow(
            id, slug, name, status, planCode, cover.State,
            cover.Anchor?.PlanCode, cover.Anchor?.PricePiasters, cover.Until, cover.DaysLeft,
            (int)Math.Clamp(started - paid, int.MinValue, int.MaxValue),
            last?.PaidOn, last?.AmountPiasters);
    }

    private IQueryable<PeriodData> PeriodsQuery(int? centreId) =>
        db.CentreSubscriptions.AsNoTracking()
            .Where(s => centreId == null || s.CentreId == centreId)
            .Select(s => new PeriodData(s.CentreId, s.Id, s.PlanId, s.Plan!.Code, s.PricePiasters, s.StartsOn, s.EndsOn, s.Notes));

    private async Task<Result<CentreBilling>> SavePeriodAsync(int centreId, int? periodId, SubscriptionInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        if (input.PlanId is null)
        {
            errors.Add("planId", ErrorCodes.Required);
        }

        if (input.PricePiasters is not { } price)
        {
            errors.Add("pricePiasters", ErrorCodes.Required);
        }
        else if (price is < 0 or > CentreSubscription.MaxPricePiasters)
        {
            errors.Add("pricePiasters", ErrorCodes.OutOfRange);
        }

        foreach (var (field, day) in new[] { ("startsOn", input.StartsOn), ("endsOn", input.EndsOn) })
        {
            if (day is null)
            {
                errors.Add(field, ErrorCodes.Required);
            }
            else if (day < Earliest || day > Latest)
            {
                errors.Add(field, ErrorCodes.OutOfRange);
            }
        }

        if (input.StartsOn is { } s && input.EndsOn is { } e && e < s && s >= Earliest && e >= Earliest)
        {
            errors.Add("endsOn", ErrorCodes.BeforeStart);
        }

        var notes = Input.OptionalText(input.Notes, CentreSubscription.NotesMaxLength, "notes", errors);
        if (errors.Any)
        {
            return Result<CentreBilling>.Invalid(errors);
        }

        if (!await db.Centres.AnyAsync(c => c.Id == centreId, cancellationToken))
        {
            return Result<CentreBilling>.NotFound();
        }

        var found = await db.Plans.AsNoTracking().Where(p => p.Id == input.PlanId).Select(p => new { p.Id, p.Code }).FirstOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return Result<CentreBilling>.Invalid("planId", ErrorCodes.NotFound);
        }

        CentreSubscription? period = null;
        if (periodId is { } existing)
        {
            period = await db.CentreSubscriptions.FirstOrDefaultAsync(p => p.Id == existing && p.CentreId == centreId, cancellationToken);
            if (period is null)
            {
                return Result<CentreBilling>.NotFound();
            }
        }

        var startsOn = input.StartsOn!.Value;
        var endsOn = input.EndsOn!.Value;
        var overlaps = await db.CentreSubscriptions.AnyAsync(
            p => p.CentreId == centreId && p.Id != (periodId ?? 0) && p.StartsOn <= endsOn && p.EndsOn >= startsOn,
            cancellationToken);
        if (overlaps)
        {
            return Result<CentreBilling>.Conflict("startsOn", ErrorCodes.Overlaps);
        }

        var plan = found;
        var newPrice = input.PricePiasters!.Value;
        if (period is null)
        {
            await audit.AddForAsync(
                centreId,
                () => new CentreSubscription
                {
                    CentreId = centreId,
                    PlanId = plan.Id,
                    PricePiasters = newPrice,
                    StartsOn = startsOn,
                    EndsOn = endsOn,
                    Notes = notes,
                    CreatedAtUtc = DateTime.UtcNow,
                },
                AuditActions.BillingPeriodAdded,
                "subscription",
                p => p.Id,
                p => Details(plan.Code, p),
                cancellationToken);
        }
        else
        {
            period.PlanId = plan.Id;
            period.PricePiasters = newPrice;
            period.StartsOn = startsOn;
            period.EndsOn = endsOn;
            period.Notes = notes;
            period.UpdatedAtUtc = DateTime.UtcNow;
            audit.RecordFor(centreId, AuditActions.BillingPeriodUpdated, "subscription", period.Id, Details(plan.Code, period));
            await db.SaveChangesAsync(cancellationToken);
        }

        return await ForCentreAsync(centreId, cancellationToken);
    }

    private static object PeriodDetails(CentreSubscription period) => Details(period.Plan?.Code, period);

    private static object Details(string? plan, CentreSubscription period) =>
        new { Plan = plan, period.PricePiasters, StartsOn = Format(period.StartsOn), EndsOn = Format(period.EndsOn) };

    private static object PaymentDetails(CentrePayment payment) =>
        new { payment.AmountPiasters, PaidOn = Format(payment.PaidOn), payment.Method };

    private static string Format(DateOnly day) => day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
}
