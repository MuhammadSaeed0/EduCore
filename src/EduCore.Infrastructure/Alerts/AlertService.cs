using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EduCore.Domain.Alerts;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Alerts;

/// <param name="AbsencesInARow">Sessions in a row a student misses without an excuse before the centre is told.</param>
/// <param name="DueAfterDay">The day of the month after which what is still due for the month is late.</param>
public sealed record AlertSettings(int AbsencesInARow, int DueAfterDay)
{
    public const int DefaultAbsencesInARow = 3;
    public const int DefaultDueAfterDay = 10;
    public const int MinAbsencesInARow = 2;

    /// <summary>Every month has it.</summary>
    public const int MaxDueAfterDay = 28;

    public bool IsLate(DateOnly today) => today.Day > DueAfterDay;
}

public sealed record AlertGroup(int Id, string Name, int Students, int Capacity);

public sealed record AlertLimit(string Key, string Name, int Usage, int Value);

/// <summary>One line of the bell's panel; what a kind does not use is null.</summary>
/// <param name="Version">Changes with what is in the alert, so only what was seen is dismissed.</param>
/// <param name="Count">Students, groups or limits, by the kind.</param>
public sealed record AlertView(
    string Kind,
    string Version,
    int Count,
    IReadOnlyList<string>? Names = null,
    int? InARow = null,
    DateOnly? Month = null,
    int? TotalPiasters = null,
    IReadOnlyList<AlertGroup>? Groups = null,
    IReadOnlyList<AlertLimit>? Limits = null);

/// <param name="Members">What is in it, one word each: a dismissal covers these and nothing newer.</param>
public sealed record CentreAlert(IReadOnlySet<string> Members, AlertView View);

public sealed record AlertDismissInput(string? Version);

/// <summary>
/// What needs someone's attention in the centre now, worked out when asked: nothing runs in the
/// background. Each person sees what their role and the centre's features open, and may dismiss an
/// alert until something new is in it.
/// </summary>
public sealed class AlertService(
    EduCoreDbContext db,
    ITenantContext tenant,
    CentreClock clock,
    AlertCache cache,
    FeatureService features,
    AbsenceReportService absences,
    AuditLog audit)
{
    public const string Absences = "absences";
    public const string MoneyDue = "money_due";
    public const string Groups = "groups";
    public const string Limits = "limits";

    /// <summary>A group with this many seats left, or fewer, is nearly full.</summary>
    public const int SeatsLeft = 2;

    /// <summary>The panel names this many and counts the rest.</summary>
    private const int Named = 3;

    /// <summary>The plan limits worth a warning, from this share of them used.</summary>
    private static readonly string[] WatchedLimits = [LimitKeys.Students, LimitKeys.Groups, LimitKeys.Staff];
    private static readonly int[] LimitBands = [100, 90, 80];

    public async Task<IReadOnlyList<AlertView>> ListAsync(int userId, bool isManager, CancellationToken cancellationToken = default)
    {
        var all = await AllAsync(cancellationToken);
        var dismissals = await db.AlertDismissals.AsNoTracking().Where(d => d.UserId == userId).ToListAsync(cancellationToken);
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dismissal in dismissals)
        {
            var current = all.FirstOrDefault(a => a.View.Kind == dismissal.Kind)?.Members;
            var dismissed = dismissal.Members.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var still = dismissed.Where(m => current?.Contains(m) == true).ToList();
            if (current is not null && still.Count == current.Count)
            {
                hidden.Add(dismissal.Kind);
            }

            // What went away is forgotten, so it counts as new if it comes back.
            if (still.Count < dismissed.Length)
            {
                await ForgetAsync(dismissal, still, cancellationToken);
            }
        }

        return [.. (await AllowedAsync(all, isManager, cancellationToken)).Where(a => !hidden.Contains(a.View.Kind)).Select(a => a.View)];
    }

    /// <summary>Hides the alert for this person if it is still what they saw, and answers what is left.</summary>
    public async Task<IReadOnlyList<AlertView>> DismissAsync(
        string kind, AlertDismissInput input, int userId, bool isManager, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var allowed = await AllowedAsync(await AllAsync(cancellationToken), isManager, cancellationToken);
        if (allowed.FirstOrDefault(a => a.View.Kind == kind && a.View.Version == input.Version) is { } alert)
        {
            var row = await db.AlertDismissals.FirstOrDefaultAsync(d => d.UserId == userId && d.Kind == kind, cancellationToken);
            if (row is null)
            {
                row = new AlertDismissal { UserId = userId, Kind = kind };
                db.AlertDismissals.Add(row);
            }

            row.Members = string.Join(' ', alert.Members);
            row.DismissedAtUtc = DateTime.UtcNow;
            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (DbErrors.IsRace(exception))
            {
                // The same person dismissed it in another tab at the same moment.
                db.ChangeTracker.Clear();
            }
        }

        return await ListAsync(userId, isManager, cancellationToken);
    }

    public async Task<AlertSettings> SettingsAsync(CancellationToken cancellationToken = default)
    {
        var centreId = tenant.CentreId;
        var row = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new { c.AlertAbsencesInARow, c.AlertDueAfterDay })
            .FirstAsync(cancellationToken);
        return View(row.AlertAbsencesInARow, row.AlertDueAfterDay);
    }

    public async Task<Result<AlertSettings>> SetSettingsAsync(AlertSettings input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        if (input.AbsencesInARow is < AlertSettings.MinAbsencesInARow or > AbsenceReportService.MaxConsecutive)
        {
            errors.Add("absencesInARow", ErrorCodes.OutOfRange);
        }

        if (input.DueAfterDay is < 1 or > AlertSettings.MaxDueAfterDay)
        {
            errors.Add("dueAfterDay", ErrorCodes.OutOfRange);
        }

        if (errors.Any)
        {
            return Result<AlertSettings>.Invalid(errors);
        }

        var centreId = tenant.CentreId;
        var centre = await db.Centres.FirstAsync(c => c.Id == centreId, cancellationToken);
        if (View(centre.AlertAbsencesInARow, centre.AlertDueAfterDay) != input)
        {
            centre.AlertAbsencesInARow = input.AbsencesInARow;
            centre.AlertDueAfterDay = input.DueAfterDay;
            audit.Record(AuditActions.AlertSettingsSet, "Centre", centreId, input);
            await db.SaveChangesAsync(cancellationToken);
            cache.Clear(centreId);
        }

        return Result<AlertSettings>.Ok(input);
    }

    private static AlertSettings View(int? absencesInARow, int? dueAfterDay) => new(
        absencesInARow ?? AlertSettings.DefaultAbsencesInARow, dueAfterDay ?? AlertSettings.DefaultDueAfterDay);

    /// <summary>The alerts whose page this person can open.</summary>
    private async Task<IReadOnlyList<CentreAlert>> AllowedAsync(IReadOnlyList<CentreAlert> all, bool isManager, CancellationToken cancellationToken)
    {
        var allowed = new List<CentreAlert>(all.Count);
        foreach (var alert in all)
        {
            if (alert.View.Kind switch
            {
                Absences => await features.IsEnabledAsync(FeatureKeys.Attendance, cancellationToken),
                MoneyDue => await features.IsEnabledAsync(FeatureKeys.Billing, cancellationToken),
                Limits => isManager,
                _ => true,
            })
            {
                allowed.Add(alert);
            }
        }

        return allowed;
    }

    private async Task ForgetAsync(AlertDismissal dismissal, List<string> still, CancellationToken cancellationToken)
    {
        // Only the row as it was read: a dismissal made meanwhile stays.
        var row = db.AlertDismissals.Where(d => d.Id == dismissal.Id && d.DismissedAtUtc == dismissal.DismissedAtUtc);
        if (still.Count == 0)
        {
            await row.ExecuteDeleteAsync(cancellationToken);
            return;
        }

        var members = string.Join(' ', still);
        await row.ExecuteUpdateAsync(s => s.SetProperty(d => d.Members, members), cancellationToken);
    }

    private Task<IReadOnlyList<CentreAlert>> AllAsync(CancellationToken cancellationToken) =>
        cache.GetAsync(tenant.CentreId, () => WorkOutAsync(cancellationToken));

    private async Task<IReadOnlyList<CentreAlert>> WorkOutAsync(CancellationToken cancellationToken)
    {
        var settings = await SettingsAsync(cancellationToken);
        var today = clock.Today;
        CentreAlert?[] alerts =
        [
            await AbsencesAsync(settings.AbsencesInARow, Months.Start(today), cancellationToken),
            settings.IsLate(today) ? await MoneyDueAsync(Months.Start(today), cancellationToken) : null,
            await GroupsAsync(cancellationToken),
            await LimitsAsync(cancellationToken),
        ];
        return [.. alerts.OfType<CentreAlert>()];
    }

    /// <summary>This month's absence report, only those absent that many sessions in a row.</summary>
    private async Task<CentreAlert?> AbsencesAsync(int inARow, DateOnly month, CancellationToken cancellationToken)
    {
        var report = await absences.ReportAsync(
            new AbsenceQuery(month, MinAbsences: inARow, Consecutive: inARow, ConsecutiveOnly: true), cancellationToken);
        var rows = report.Items.OrderByDescending(r => r.LongestRun).ThenBy(r => r.FullName, StringComparer.Ordinal).ToList();
        return Alert(
            rows.Select(r => string.Create(CultureInfo.InvariantCulture, $"{month:yyyyMM}/{r.StudentId}/{r.LongestRun}")),
            version => new AlertView(Absences, version, rows.Count, Names: [.. rows.Take(Named).Select(r => r.FullName)], InARow: inARow));
    }

    /// <summary>What is left of this month's charges. Dismissing it is for the whole month.</summary>
    private async Task<CentreAlert?> MoneyDueAsync(DateOnly month, CancellationToken cancellationToken)
    {
        var due = await db.MonthlyCharges.AsNoTracking()
            .Where(c => c.Month == month && c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters > 0)
            .GroupBy(c => 1)
            .Select(g => new
            {
                Students = g.Select(c => c.StudentId).Distinct().Count(),
                Total = g.Sum(c => c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters),
            })
            .FirstOrDefaultAsync(cancellationToken);
        return Alert(
            due is null ? [] : [month.ToString("yyyyMM", CultureInfo.InvariantCulture)],
            version => new AlertView(MoneyDue, version, due!.Students, Month: month, TotalPiasters: due.Total));
    }

    private async Task<CentreAlert?> GroupsAsync(CancellationToken cancellationToken)
    {
        var groups = await db.Groups.AsNoTracking()
            .Where(g => g.IsActive && g.Capacity != null)
            .Select(g => new { g.Id, g.Name, Students = db.Enrollments.Count(e => e.GroupId == g.Id && e.LeftOn == null), Capacity = g.Capacity!.Value })
            .Where(g => g.Capacity - g.Students <= SeatsLeft)
            .Select(g => new AlertGroup(g.Id, g.Name, g.Students, g.Capacity))
            .ToListAsync(cancellationToken);
        groups = [.. groups.OrderBy(g => g.Capacity - g.Students).ThenBy(g => g.Name, StringComparer.Ordinal)];
        return Alert(
            groups.Select(g => $"{g.Id}/{(g.Students >= g.Capacity ? "full" : "near")}"),
            version => new AlertView(Groups, version, groups.Count, Groups: [.. groups.Take(Named)]));
    }

    private async Task<CentreAlert?> LimitsAsync(CancellationToken cancellationToken)
    {
        var rows = await db.CentreLimits.AsNoTracking()
            .Where(l => WatchedLimits.Contains(l.Key) && !l.IsUnlimited && l.Value > 0)
            .Select(l => new { l.Key, l.Value })
            .ToListAsync(cancellationToken);
        var near = new List<(AlertLimit Limit, int Band)>();
        foreach (var row in rows.OrderBy(r => Array.IndexOf(WatchedLimits, r.Key)))
        {
            var definition = LimitKeys.Find(row.Key)!;
            var usage = await definition.Usage(db, tenant.CentreId, cancellationToken);
            var band = LimitBands.FirstOrDefault(b => usage * 100L >= (long)row.Value * b);
            if (band > 0)
            {
                near.Add((new AlertLimit(row.Key, definition.Name, usage, row.Value), band));
            }
        }

        return Alert(
            near.Select(n => $"{n.Limit.Key}/{n.Band}"),
            version => new AlertView(Limits, version, near.Count, Limits: [.. near.Select(n => n.Limit)]));
    }

    private static CentreAlert? Alert(IEnumerable<string> members, Func<string, AlertView> view)
    {
        var all = members.ToHashSet(StringComparer.Ordinal);
        if (all.Count == 0)
        {
            return null;
        }

        var text = string.Join(' ', all.Order(StringComparer.Ordinal));
        return new CentreAlert(all, view(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16]));
    }
}
