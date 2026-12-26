using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Platform;

/// <summary>What a centre uses of one limit. <see cref="Value"/> is null while unlimited.</summary>
public sealed record CentreLimitUsage(string Key, string Name, int Usage, int? Value);

public sealed partial class PlatformCentreService
{
    /// <summary>Only the tenant filter is set aside below; any other filter still applies.</summary>
    private static readonly string[] TenantFilterOnly = [EduCoreDbContext.TenantFilter];

    /// <summary>
    /// Every centre with its plan, primary domain, what it uses of each limit, its limits and its
    /// own latest action (platform actions on it do not count), in one query, and where its
    /// subscription stands, in a second one.
    /// <para>
    /// The platform host resolves no centre, so the tenant filter would match nothing here: this
    /// is the one reviewed place that sets it aside (listed in TenantIsolationDataTests). It
    /// reads counts per centre, never rows, for platform admins only. The conditions mirror
    /// <see cref="LimitKeys"/>, so the figures match each centre's limits tab (a test compares them).
    /// </para>
    /// </summary>
    public async Task<IReadOnlyList<CentreSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        var rows = await db.Centres.AsNoTracking()
            .OrderBy(c => c.Name)
            .Select(c => new
            {
                c.Id,
                c.Slug,
                c.Name,
                c.Status,
                c.PlanId,
                c.IsEarlyCentre,
                PlanCode = c.Plan!.Code,
                PlanName = c.Plan.Name,
                Host = c.Domains.Where(d => d.IsPrimary).Select(d => d.HostName).FirstOrDefault(),
                Students = db.Students.IgnoreQueryFilters(TenantFilterOnly).Count(s => s.CentreId == c.Id && s.IsActive),
                Teachers = db.Teachers.IgnoreQueryFilters(TenantFilterOnly).Count(t => t.CentreId == c.Id && t.IsActive),
                Staff = db.Users.Count(u => u.CentreId == c.Id && u.IsActive && u.TeacherId == null),
                Groups = db.Groups.IgnoreQueryFilters(TenantFilterOnly).Count(g => g.CentreId == c.Id && g.IsActive),
                Grades = db.Grades.IgnoreQueryFilters(TenantFilterOnly).Count(g => g.CentreId == c.Id && g.IsActive),
                Subjects = db.Subjects.IgnoreQueryFilters(TenantFilterOnly).Count(s => s.CentreId == c.Id && s.IsActive),
                Enrollments = db.Enrollments.IgnoreQueryFilters(TenantFilterOnly).Count(e => e.CentreId == c.Id && e.LeftOn == null),
                Exams = db.Exams.IgnoreQueryFilters(TenantFilterOnly).Count(e => e.CentreId == c.Id),
                Expenses = db.Expenses.IgnoreQueryFilters(TenantFilterOnly).Count(e => e.CentreId == c.Id && e.VoidedAtUtc == null),
                Payments = db.Payments.IgnoreQueryFilters(TenantFilterOnly).Count(p => p.CentreId == c.Id && p.VoidedAtUtc == null),
                Charges = db.MonthlyCharges.IgnoreQueryFilters(TenantFilterOnly).Count(m => m.CentreId == c.Id),
                Payouts = db.TeacherPayouts.IgnoreQueryFilters(TenantFilterOnly).Count(p => p.CentreId == c.Id && p.VoidedAtUtc == null),
                Sessions = db.GroupSessions.IgnoreQueryFilters(TenantFilterOnly).Count(s => s.CentreId == c.Id),
                Limits = db.CentreLimits.IgnoreQueryFilters(TenantFilterOnly)
                    .Where(l => l.CentreId == c.Id)
                    .Select(l => new { l.Key, l.Value, l.IsUnlimited })
                    .ToList(),
                LastActivityUtc = db.AuditEntries
                    .Where(a => a.CentreId == c.Id && !a.ByPlatform)
                    .OrderByDescending(a => a.Id)
                    .Select(a => (DateTime?)a.CreatedAtUtc)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var standings = await billing.StandingsAsync(cancellationToken);
        var none = new CentreStanding(SubscriptionState.None, null);
        return rows.Select(r =>
        {
            var usage = new Dictionary<string, int>
            {
                [LimitKeys.Students] = r.Students,
                [LimitKeys.Teachers] = r.Teachers,
                [LimitKeys.Staff] = r.Staff,
                [LimitKeys.Groups] = r.Groups,
                [LimitKeys.Grades] = r.Grades,
                [LimitKeys.Subjects] = r.Subjects,
                [LimitKeys.Enrollments] = r.Enrollments,
                [LimitKeys.Exams] = r.Exams,
                [LimitKeys.Expenses] = r.Expenses,
                [LimitKeys.Payments] = r.Payments,
                [LimitKeys.Charges] = r.Charges,
                [LimitKeys.Payouts] = r.Payouts,
                [LimitKeys.AttendanceSessions] = r.Sessions,
            };
            var own = r.Limits.ToDictionary(l => l.Key, l => new OwnLimit(l.Value, l.IsUnlimited));
            var limits = LimitKeys.All
                .Select(d => new CentreLimitUsage(
                    d.Key, d.Name, usage[d.Key], PlanLimits.Effective(r.PlanId, r.IsEarlyCentre, d.Key, own.GetValueOrDefault(d.Key))))
                .ToList();
            return new CentreSummary(r.Id, r.Slug, r.Name, r.Status, r.PlanCode, r.PlanName, r.Host, limits, r.LastActivityUtc, standings.GetValueOrDefault(r.Id, none));
        }).ToList();
    }
}
