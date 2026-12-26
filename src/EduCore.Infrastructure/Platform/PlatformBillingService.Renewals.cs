using System.Globalization;
using EduCore.Domain.Billing;
using EduCore.Domain.PlatformBilling;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Platform;

/// <summary>
/// The period that would renew a centre: the last one's plan, price and length, from the day after
/// it ends. <see cref="Months"/> is the length in whole months, or null when it is not whole
/// months; <see cref="Days"/> is then the length to repeat.
/// </summary>
public sealed record RenewalOffer(int PlanId, string PlanCode, int PricePiasters, DateOnly StartsOn, DateOnly EndsOn, int? Months, int Days);

/// <summary>Where a centre stands today, for its badge in the centres list.</summary>
public sealed record CentreStanding(SubscriptionState State, int? DaysLeft);

/// <summary>A period a payment went to, and how much of the payment.</summary>
public sealed record ReceiptPeriod(string PlanCode, DateOnly StartsOn, DateOnly EndsOn, int PricePiasters, int AmountPiasters);

/// <summary>
/// The paper a centre gets for a payment. The platform's own notes on the payment are not on it.
/// <see cref="AheadPiasters"/> is what is left once every recorded period is paid.
/// </summary>
public sealed record CentreReceipt(
    int Number,
    string? IssuerName,
    string CentreName,
    string? CentrePhone,
    string? CentreAddress,
    int AmountPiasters,
    DateOnly PaidOn,
    PaymentMethod Method,
    string? Reference,
    string RecordedByName,
    IReadOnlyList<ReceiptPeriod> Periods,
    int AheadPiasters);

/// <param name="Phone">The WhatsApp number in international form, digits only.</param>
/// <param name="Text">The reminder, ready to send.</param>
public sealed record RenewalReminder(string Phone, string Text, string ManagerName);

/// <param name="Template">The wording in use: the platform's own, or the default.</param>
public sealed record BillingSettingsView(
    string? IssuerName, string Template, bool IsDefault, string DefaultTemplate, IReadOnlyList<string> Placeholders);

public sealed record BillingSettingsInput(string? IssuerName, string? Template);

/// <summary>Renewing: the next period offered, receipts, the reminder and its wording.</summary>
public sealed partial class PlatformBillingService
{
    private const string ManagerName = "{اسم_المدير}";
    private const string CentreName = "{اسم_السنتر}";
    private const string CoveredUntil = "{تاريخ_الانتهاء}";
    private const string RenewalPrice = "{سعر_التجديد}";
    private const string RenewalStart = "{بداية_التجديد}";
    private const string RenewalEnd = "{نهاية_التجديد}";
    private const string Owed = "{المستحق}";
    private const string IssuerName = "{اسم_الجهة}";

    private static readonly string[] Placeholders =
        [ManagerName, CentreName, CoveredUntil, RenewalPrice, RenewalStart, RenewalEnd, Owed, IssuerName];

    /// <summary>Reads right both before the cover ends and after.</summary>
    private static readonly string DefaultReminder =
        $"السلام عليكم {ManagerName}\n" +
        $"اشتراك {CentreName} مغطى حتى {CoveredUntil}.\n" +
        $"التجديد بنفس الخطة: {RenewalPrice} للفترة من {RenewalStart} إلى {RenewalEnd}.\n" +
        "لو حضرتك جددت بالفعل، تجاهل الرسالة دي.\n" +
        IssuerName;

    /// <summary>Every centre with a period recorded, and where it stands today.</summary>
    public async Task<IReadOnlyDictionary<int, CentreStanding>> StandingsAsync(CancellationToken cancellationToken = default)
    {
        var today = clock.Today;
        var periods = await PeriodsQuery(null).ToListAsync(cancellationToken);
        return periods.GroupBy(p => p.CentreId).ToDictionary(g => g.Key, g =>
        {
            var cover = CoverOf([.. g], today);
            return new CentreStanding(cover.State, cover.DaysLeft);
        });
    }

    /// <summary>
    /// A payment's receipt. Payments are not tied to periods, so what it covers is worked out as
    /// what is owed is: the centre's payments, oldest first, pay its periods, oldest first.
    /// </summary>
    public async Task<Result<CentreReceipt>> ReceiptAsync(int centreId, int paymentId, CancellationToken cancellationToken = default)
    {
        var payments = await db.CentrePayments.AsNoTracking()
            .Where(p => p.CentreId == centreId)
            .OrderBy(p => p.PaidOn).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);
        var payment = payments.Find(p => p.Id == paymentId);
        if (payment is null)
        {
            return Result<CentreReceipt>.NotFound();
        }

        var centre = await db.Centres.AsNoTracking().Where(c => c.Id == centreId)
            .Select(c => new { c.Name, c.Phone, c.Address })
            .FirstAsync(cancellationToken);
        var periods = await PeriodsQuery(centreId).ToListAsync(cancellationToken);
        var issuer = await db.PlatformBillingSettings.AsNoTracking().Select(s => s.IssuerName).FirstOrDefaultAsync(cancellationToken);

        // The payment is the stretch [from, to) of all the money paid; each period is a stretch of all the prices.
        var from = payments.TakeWhile(p => p.Id != paymentId).Sum(p => (long)p.AmountPiasters);
        var to = from + payment.AmountPiasters;
        var covered = new List<ReceiptPeriod>();
        long start = 0;
        foreach (var period in periods.OrderBy(p => p.StartsOn))
        {
            var end = start + period.PricePiasters;
            var amount = Math.Min(to, end) - Math.Max(from, start);
            if (amount > 0)
            {
                covered.Add(new ReceiptPeriod(period.PlanCode, period.StartsOn, period.EndsOn, period.PricePiasters, (int)amount));
            }

            start = end;
        }

        return Result<CentreReceipt>.Ok(new CentreReceipt(
            payment.Id, issuer, centre.Name, centre.Phone, centre.Address,
            payment.AmountPiasters, payment.PaidOn, payment.Method, payment.Reference, payment.RecordedByName,
            covered, payment.AmountPiasters - covered.Sum(p => p.AmountPiasters)));
    }

    /// <summary>
    /// The renewal reminder for the centre's owner, or else another active manager with a mobile.
    /// The centre's own number is never used: an employee may answer it, and what the platform
    /// bills is not theirs to see. Nothing is sent from here; opening it is recorded.
    /// </summary>
    public async Task<Result<RenewalReminder>> RemindAsync(int centreId, CancellationToken cancellationToken = default)
    {
        var found = await ForCentreAsync(centreId, cancellationToken);
        if (found.Value is not { } billing)
        {
            return Result<RenewalReminder>.NotFound();
        }

        if (billing.Renewal is not { } renewal || billing.Summary.CoveredUntil is not { } until)
        {
            return Result<RenewalReminder>.Conflict("subscription", ErrorCodes.NoSubscription);
        }

        var managers = await (
                from user in db.Users.AsNoTracking()
                join userRole in db.UserRoles on user.Id equals userRole.UserId
                join role in db.Roles on userRole.RoleId equals role.Id
                where user.CentreId == centreId && role.Name == Roles.Manager && user.IsActive && user.PhoneNumber != null
                select new { user.Id, user.FullName, user.PhoneNumber, IsOwner = user.ManagerLevel == ManagerLevel.Owner })
            .ToListAsync(cancellationToken);
        var to = managers
            .OrderByDescending(m => m.IsOwner).ThenBy(m => m.Id)
            .Select(m => new { m.FullName, Phone = ReminderService.WhatsAppNumber(m.PhoneNumber) })
            .FirstOrDefault(m => m.Phone is not null);
        if (to is null)
        {
            return Result<RenewalReminder>.Conflict("phone", ErrorCodes.NoManagerMobile);
        }

        var settings = await db.PlatformBillingSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        var text = ReminderService.Render(settings?.ReminderTemplate ?? DefaultReminder, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [ManagerName] = to.FullName,
            [CentreName] = billing.Summary.Name,
            [CoveredUntil] = Shown(until),
            [RenewalPrice] = ReminderService.FormatMoney(renewal.PricePiasters),
            [RenewalStart] = Shown(renewal.StartsOn),
            [RenewalEnd] = Shown(renewal.EndsOn),
            [Owed] = ReminderService.FormatMoney(Math.Max(0, billing.Summary.OwedPiasters)),
            [IssuerName] = settings?.IssuerName ?? "",
        });

        audit.RecordFor(centreId, AuditActions.BillingReminderSent, "subscription", null, new { to.FullName, CoveredUntil = Format(until) });
        await db.SaveChangesAsync(cancellationToken);
        return Result<RenewalReminder>.Ok(new RenewalReminder(to.Phone!, text, to.FullName));
    }

    public async Task<BillingSettingsView> SettingsAsync(CancellationToken cancellationToken = default) =>
        View(await db.PlatformBillingSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken));

    /// <summary>Saves both values; a blank wording, or the default itself, goes back to the default.</summary>
    public async Task<Result<BillingSettingsView>> SetSettingsAsync(BillingSettingsInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var issuer = Input.OptionalText(input.IssuerName, PlatformBillingSettings.IssuerNameMaxLength, "issuerName", errors);
        var text = ReminderService.Normalize(input.Template);
        if (text.Length > PlatformBillingSettings.ReminderTemplateMaxLength)
        {
            errors.Add("template", ErrorCodes.TooLong);
        }

        if (errors.Any)
        {
            return Result<BillingSettingsView>.Invalid(errors);
        }

        var own = text.Length == 0 || text == DefaultReminder ? null : text;
        return await locks.RunPlatformAsync(CentreLocks.BillingSettings, "settings", async ct =>
        {
            var settings = await db.PlatformBillingSettings.FirstOrDefaultAsync(ct);
            if (settings is null)
            {
                settings = new PlatformBillingSettings();
                db.PlatformBillingSettings.Add(settings);
            }

            if (settings.IssuerName != issuer || settings.ReminderTemplate != own)
            {
                (settings.IssuerName, settings.ReminderTemplate) = (issuer, own);
                audit.Record(AuditActions.BillingSettingsSet, "billing_settings", null, new { IssuerName = issuer, IsDefault = own is null });
            }

            settings.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Result<BillingSettingsView>.Ok(View(settings));
        }, cancellationToken);
    }

    /// <summary>The same plan, price and length again, from the day after the last period ends.</summary>
    private static RenewalOffer? RenewalOf(IReadOnlyList<PeriodData> periods)
    {
        if (periods.MaxBy(p => p.EndsOn) is not { } last)
        {
            return null;
        }

        var startsOn = last.EndsOn.AddDays(1);
        var days = startsOn.DayNumber - last.StartsOn.DayNumber;
        var months = ((startsOn.Year - last.StartsOn.Year) * 12) + startsOn.Month - last.StartsOn.Month;
        var whole = months > 0 && last.StartsOn.AddMonths(months) == startsOn;
        var next = whole ? startsOn.AddMonths(months) : startsOn.AddDays(days);
        return new RenewalOffer(last.PlanId, last.PlanCode, last.PricePiasters, startsOn, next.AddDays(-1), whole ? months : null, days);
    }

    private static BillingSettingsView View(PlatformBillingSettings? settings) =>
        new(settings?.IssuerName, settings?.ReminderTemplate ?? DefaultReminder, settings?.ReminderTemplate is null, DefaultReminder, Placeholders);

    /// <summary>As the screens show a day: "05/12/2026".</summary>
    private static string Shown(DateOnly day) => day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
}
