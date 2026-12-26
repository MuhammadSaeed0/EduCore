using EduCore.Infrastructure.Limits;
using EduCore.Domain.Payroll;
using EduCore.Domain.Attendance;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Payroll;

/// <summary>
/// A rule to set from a month on (default: the current month); a null kind means no rule from
/// then. Earlier months keep the rule they had.
/// </summary>
public sealed record PayRuleInput(PayKind? Kind, int? PercentBasisPoints, int? AmountPiasters, DateOnly? From = null);

public sealed record PayRuleView(PayKind Kind, int? PercentBasisPoints, int? AmountPiasters);

/// <summary>A group's rule as of a month.</summary>
/// <param name="From">The month the rule in effect started; null without a rule.</param>
/// <param name="NextChange">The first later month with another row (a rule change set in advance), if any.</param>
public sealed record GroupPayRuleItem(
    int GroupId,
    string GroupName,
    int TeacherId,
    string TeacherName,
    bool IsActive,
    PayRuleView? Rule,
    DateOnly? From,
    DateOnly? NextChange);

/// <param name="CollectedPiasters">What was collected for the group's charges of the month (percentage rules).</param>
/// <param name="Sessions">Sessions held in the month.</param>
public sealed record PayLine(
    int GroupId,
    string GroupName,
    PayRuleView Rule,
    int Charges,
    int CollectedPiasters,
    int Sessions,
    int DuePiasters,
    int CancelledSessions,
    int MakeUpSessions);

public sealed record TeacherStatement(
    int TeacherId,
    string TeacherName,
    IReadOnlyList<PayLine> Lines,
    int DuePiasters,
    int PaidPiasters,
    int RemainingPiasters);

public sealed record UnruledGroup(int GroupId, string GroupName, int TeacherId, string TeacherName);

/// <summary>
/// What each teacher earned in a month by their groups' rules, what was paid for that month, and
/// what is left. Groups that had sessions or charges in the month but have no rule are listed apart.
/// </summary>
public sealed record PayrollStatement(
    DateOnly Month,
    IReadOnlyList<TeacherStatement> Teachers,
    IReadOnlyList<UnruledGroup> GroupsWithoutRule,
    int DuePiasters,
    int PaidPiasters,
    int RemainingPiasters);

public sealed record PayoutInput(int TeacherId, DateOnly Month, int AmountPiasters, DateOnly? PaidOn, string? Notes);

public sealed record PayoutView(
    int Id,
    int Number,
    int TeacherId,
    string TeacherName,
    DateOnly Month,
    int AmountPiasters,
    DateOnly PaidOn,
    string? Notes,
    string RecordedByName,
    DateTime CreatedAtUtc,
    bool IsVoided,
    DateTime? VoidedAtUtc,
    string? VoidedByName,
    string? VoidReason);

public sealed record PayoutQuery(DateOnly? Month = null, int? TeacherId = null, bool IncludeVoided = true, int Page = 1, int PageSize = PayoutQuery.DefaultPageSize)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
}

/// <summary>
/// Teacher pay (full plan, managers): a rule per group, the monthly statement computed from those
/// rules, and payouts. The group's current teacher earns its lines; a payout keeps the teacher it
/// was paid to. Each change is one SaveChanges with its audit entry.
/// </summary>
public sealed class PayrollService(EduCoreDbContext db, CentreClock clock, AuditLog audit, BooksService books, LimitService limits)
{
    private const int Attempts = 3;

    /// <summary>Every active group (and archived ones with a rule) with its rule as of the month.</summary>
    public async Task<IReadOnlyList<GroupPayRuleItem>> RulesAsync(DateOnly month, CancellationToken cancellationToken = default)
    {
        var groups = await db.Groups.AsNoTracking()
            .Select(g => new { g.Id, g.Name, g.TeacherId, TeacherName = g.Teacher!.FullName, g.IsActive })
            .ToListAsync(cancellationToken);
        var rows = await RuleRowsAsync(null, cancellationToken);
        return groups
            .Select(g => Item(g.Id, g.Name, g.TeacherId, g.TeacherName, g.IsActive, rows[g.Id], Months.Start(month)))
            .Where(g => g.IsActive || g.Rule is not null)
            .OrderBy(g => g.TeacherName, StringComparer.Ordinal).ThenBy(g => g.GroupName, StringComparer.Ordinal).ThenBy(g => g.GroupId)
            .ToList();
    }

    public async Task<Result<GroupPayRuleItem>> SetRuleAsync(int groupId, PayRuleInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await books.WriteAsync("from", ct => SetRuleLockedAsync(groupId, input, ct), cancellationToken);
            }
            catch (DbUpdateException exception) when (attempt < Attempts && DbErrors.IsRace(exception))
            {
                // Two managers set the group's rule for the same month at once: update the other one's row.
                db.ChangeTracker.Clear();
            }
            catch (DbUpdateException exception) when (DbErrors.IsRace(exception))
            {
                db.ChangeTracker.Clear();
                return Result<GroupPayRuleItem>.Conflict("from", ErrorCodes.Busy);
            }
        }
    }

    private async Task<Result<GroupPayRuleItem>> SetRuleLockedAsync(int groupId, PayRuleInput input, CancellationToken cancellationToken)
    {
        var group = await db.Groups.Where(g => g.Id == groupId)
            .Select(g => new { g.Id, g.Name, g.TeacherId, TeacherName = g.Teacher!.FullName, g.IsActive })
            .FirstOrDefaultAsync(cancellationToken);
        if (group is null)
        {
            return Result<GroupPayRuleItem>.NotFound();
        }

        var errors = new ValidationErrors();
        int? percent = null, amount = null;
        switch (input.Kind)
        {
            case null:
                break;
            case PayKind.Percentage:
                percent = input.PercentBasisPoints;
                if (percent is null)
                {
                    errors.Add("percentBasisPoints", ErrorCodes.Required);
                }
                else if (percent is < 0 or > GroupPayRule.MaxPercentBasisPoints)
                {
                    errors.Add("percentBasisPoints", ErrorCodes.OutOfRange);
                }

                break;
            case PayKind.PerSession or PayKind.FixedMonthly:
                amount = input.AmountPiasters;
                if (amount is null)
                {
                    errors.Add("amountPiasters", ErrorCodes.Required);
                }
                else if (amount is < 0 or > GroupPayRule.MaxAmountPiasters)
                {
                    errors.Add("amountPiasters", ErrorCodes.OutOfRange);
                }

                break;
            default:
                errors.Add("kind", ErrorCodes.OutOfRange);
                break;
        }

        var from = input.From ?? Months.Start(clock.Today);
        if (!Months.IsMonthStart(from) || from < Months.Earliest || from > Months.Start(clock.Today).AddMonths(1))
        {
            errors.Add("from", ErrorCodes.OutOfRange);
        }
        else if (await books.IsClosedAsync(from, cancellationToken))
        {
            errors.Add("from", ErrorCodes.MonthClosed);
        }

        if (errors.Any)
        {
            return Result<GroupPayRuleItem>.Invalid(errors);
        }

        var rows = await db.GroupPayRules.Where(r => r.GroupId == groupId).ToListAsync(cancellationToken);
        var row = rows.FirstOrDefault(r => r.EffectiveFrom == from);
        var before = rows.Where(r => r.EffectiveFrom < from).MaxBy(r => r.EffectiveFrom);
        if (input.Kind is null && before?.Kind is null)
        {
            // No rule before either: nothing to store, only an earlier change at this month to drop.
            if (row is not null)
            {
                db.GroupPayRules.Remove(row);
            }
        }
        else
        {
            if (row is null)
            {
                row = new GroupPayRule { GroupId = groupId, EffectiveFrom = from };
                db.GroupPayRules.Add(row);
            }

            row.Kind = input.Kind;
            row.PercentBasisPoints = percent;
            row.AmountPiasters = amount;
        }

        audit.Record(AuditActions.PayRuleSet, "group", groupId,
            new { Group = group.Name, Kind = (int?)input.Kind, PercentBasisPoints = percent, AmountPiasters = amount, From = Months.Format(from) });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        var saved = await RuleRowsAsync(groupId, cancellationToken);
        return Result<GroupPayRuleItem>.Ok(Item(group.Id, group.Name, group.TeacherId, group.TeacherName, group.IsActive, saved[groupId], from));
    }

    /// <summary>
    /// Cancels a change set ahead: the group's row starting at <paramref name="from"/>, a month
    /// after the current one, is removed, so the rule before it carries on. Rows of this month or
    /// earlier are history and stay (set a new rule instead). Answers the group as of this month.
    /// </summary>
    public async Task<Result<GroupPayRuleItem>> CancelChangeAsync(int groupId, DateOnly from, CancellationToken cancellationToken = default)
    {
        try
        {
            return await books.WriteAsync("from", ct => CancelChangeLockedAsync(groupId, from, ct), cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another manager cancelled it at the same moment.
            db.ChangeTracker.Clear();
            return Result<GroupPayRuleItem>.NotFound();
        }
    }

    private async Task<Result<GroupPayRuleItem>> CancelChangeLockedAsync(int groupId, DateOnly from, CancellationToken cancellationToken)
    {
        var group = await db.Groups.Where(g => g.Id == groupId)
            .Select(g => new { g.Id, g.Name, g.TeacherId, TeacherName = g.Teacher!.FullName, g.IsActive })
            .FirstOrDefaultAsync(cancellationToken);
        if (group is null)
        {
            return Result<GroupPayRuleItem>.NotFound();
        }

        var thisMonth = Months.Start(clock.Today);
        if (!Months.IsMonthStart(from) || from <= thisMonth)
        {
            return Result<GroupPayRuleItem>.Invalid("from", ErrorCodes.OutOfRange);
        }

        var row = await db.GroupPayRules.FirstOrDefaultAsync(r => r.GroupId == groupId && r.EffectiveFrom == from, cancellationToken);
        if (row is null)
        {
            return Result<GroupPayRuleItem>.NotFound();
        }

        db.GroupPayRules.Remove(row);
        audit.Record(AuditActions.PayRuleChangeCancelled, "group", groupId, new { Group = group.Name, From = Months.Format(from) });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        var saved = await RuleRowsAsync(groupId, cancellationToken);
        return Result<GroupPayRuleItem>.Ok(Item(group.Id, group.Name, group.TeacherId, group.TeacherName, group.IsActive, saved[groupId], thisMonth));
    }

    public async Task<Result<PayrollStatement>> StatementAsync(DateOnly month, CancellationToken cancellationToken = default)
    {
        if (!Months.IsMonthStart(month) || month < Months.Earliest)
        {
            return Result<PayrollStatement>.Invalid("month", ErrorCodes.OutOfRange);
        }

        var next = month.AddMonths(1);
        var charges = await db.MonthlyCharges.AsNoTracking()
            .Where(c => c.Month == month)
            .GroupBy(c => c.GroupId)
            .Select(g => new { GroupId = g.Key, Count = g.Count(), Collected = g.Sum(c => c.PaidPiasters) })
            .ToDictionaryAsync(x => x.GroupId, cancellationToken);
        var sessions = await db.GroupSessions.AsNoTracking()
            .Where(s => s.Date >= month && s.Date < next)
            .GroupBy(s => s.GroupId)
            .Select(g => new { GroupId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.GroupId, x => x.Count, cancellationToken);
        // Shown beside the sessions held: a cancelled one is not among them, a make-up is once attendance is saved.
        var changes = (await db.SessionChanges.AsNoTracking()
                .Where(c => c.Date >= month && c.Date < next)
                .Where(c => c.Kind == SessionChangeKind.Cancelled || db.GroupSessions.Any(s => s.GroupId == c.GroupId && s.Date == c.Date))
                .GroupBy(c => new { c.GroupId, c.Kind })
                .Select(g => new { g.Key.GroupId, g.Key.Kind, Count = g.Count() })
                .ToListAsync(cancellationToken))
            .ToDictionary(x => (x.GroupId, x.Kind), x => x.Count);
        var rules = await RuleRowsAsync(null, cancellationToken);
        var groups = (await db.Groups.AsNoTracking()
                .Select(g => new { g.Id, g.Name, g.TeacherId, TeacherName = g.Teacher!.FullName })
                .ToListAsync(cancellationToken))
            .Select(g => new { g.Id, g.Name, g.TeacherId, g.TeacherName, Rule = RuleView(At(rules[g.Id], month)) })
            .ToList();
        var paid = await db.TeacherPayouts.AsNoTracking()
            .Where(p => p.Month == month && p.VoidedAtUtc == null)
            .GroupBy(p => new { p.TeacherId, TeacherName = p.Teacher!.FullName })
            .Select(g => new { g.Key.TeacherId, g.Key.TeacherName, Amount = g.Sum(p => p.AmountPiasters) })
            .ToListAsync(cancellationToken);

        var lines = new List<(int TeacherId, string TeacherName, PayLine Line)>();
        var unruled = new List<UnruledGroup>();
        foreach (var group in groups)
        {
            var charge = charges.GetValueOrDefault(group.Id);
            var held = sessions.GetValueOrDefault(group.Id);
            var active = held > 0 || charge is not null;
            if (!active)
            {
                continue;
            }

            if (group.Rule is null)
            {
                unruled.Add(new UnruledGroup(group.Id, group.Name, group.TeacherId, group.TeacherName));
                continue;
            }

            var collected = charge?.Collected ?? 0;
            var due = Due(group.Rule, collected, held);
            lines.Add((group.TeacherId, group.TeacherName,
                new PayLine(
                    group.Id, group.Name, group.Rule, charge?.Count ?? 0, collected, held, due,
                    changes.GetValueOrDefault((group.Id, SessionChangeKind.Cancelled)),
                    changes.GetValueOrDefault((group.Id, SessionChangeKind.MakeUp)))));
        }

        var teachers = lines.Select(l => (l.TeacherId, l.TeacherName))
            .Concat(paid.Select(p => (p.TeacherId, p.TeacherName)))
            .Distinct()
            .Select(t =>
            {
                var own = lines.Where(l => l.TeacherId == t.TeacherId).Select(l => l.Line)
                    .OrderBy(l => l.GroupName, StringComparer.Ordinal).ThenBy(l => l.GroupId).ToList();
                var due = own.Sum(l => l.DuePiasters);
                var paidAmount = paid.Where(p => p.TeacherId == t.TeacherId).Sum(p => p.Amount);
                return new TeacherStatement(t.TeacherId, t.TeacherName, own, due, paidAmount, due - paidAmount);
            })
            .OrderBy(t => t.TeacherName, StringComparer.Ordinal).ThenBy(t => t.TeacherId)
            .ToList();
        unruled = [.. unruled.OrderBy(g => g.GroupName, StringComparer.Ordinal).ThenBy(g => g.GroupId)];

        var totalDue = teachers.Sum(t => t.DuePiasters);
        var totalPaid = teachers.Sum(t => t.PaidPiasters);
        return Result<PayrollStatement>.Ok(new PayrollStatement(month, teachers, unruled, totalDue, totalPaid, totalDue - totalPaid));
    }

    private sealed record RuleRow(int GroupId, DateOnly From, PayKind? Kind, int? PercentBasisPoints, int? AmountPiasters);

    /// <summary>Rule rows by group (one group, or all).</summary>
    private async Task<ILookup<int, RuleRow>> RuleRowsAsync(int? groupId, CancellationToken cancellationToken)
    {
        var rows = db.GroupPayRules.AsNoTracking();
        if (groupId is { } id)
        {
            rows = rows.Where(r => r.GroupId == id);
        }

        return (await rows
                .Select(r => new RuleRow(r.GroupId, r.EffectiveFrom, r.Kind, r.PercentBasisPoints, r.AmountPiasters))
                .ToListAsync(cancellationToken))
            .ToLookup(r => r.GroupId);
    }

    /// <summary>The row in effect in the month: the latest one starting in it or before.</summary>
    private static RuleRow? At(IEnumerable<RuleRow> rows, DateOnly month) =>
        rows.Where(r => r.From <= month).MaxBy(r => r.From);

    private static PayRuleView? RuleView(RuleRow? row) =>
        row?.Kind is { } kind ? new PayRuleView(kind, row.PercentBasisPoints, row.AmountPiasters) : null;

    private static GroupPayRuleItem Item(int id, string name, int teacherId, string teacherName, bool isActive, IEnumerable<RuleRow> rows, DateOnly month)
    {
        var list = rows.ToList();
        var current = At(list, month);
        var rule = RuleView(current);
        var next = list.Where(r => r.From > month).Select(r => (DateOnly?)r.From).Min();
        return new GroupPayRuleItem(id, name, teacherId, teacherName, isActive, rule, rule is null ? null : current!.From, next);
    }

    /// <summary>What a rule earns; shares are rounded down to the piaster.</summary>
    public static int Due(PayRuleView rule, int collectedPiasters, int sessions)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return rule.Kind switch
        {
            PayKind.Percentage => (int)((long)collectedPiasters * (rule.PercentBasisPoints ?? 0) / GroupPayRule.MaxPercentBasisPoints),
            PayKind.PerSession => checked(sessions * (rule.AmountPiasters ?? 0)),
            PayKind.FixedMonthly => rule.AmountPiasters ?? 0,
            _ => 0,
        };
    }

    public async Task<PagedResult<PayoutView>> PayoutsAsync(PayoutQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = Math.Clamp(query.Page, 1, StudentQuery.MaxPage);
        var pageSize = Math.Clamp(query.PageSize, 1, PayoutQuery.MaxPageSize);
        var payouts = db.TeacherPayouts.AsNoTracking();
        if (query.Month is { } month)
        {
            payouts = payouts.Where(p => p.Month == month);
        }

        if (query.TeacherId is { } teacherId)
        {
            payouts = payouts.Where(p => p.TeacherId == teacherId);
        }

        if (!query.IncludeVoided)
        {
            payouts = payouts.Where(p => p.VoidedAtUtc == null);
        }

        var total = await payouts.CountAsync(cancellationToken);
        var items = await payouts
            .OrderByDescending(p => p.PaidOn).ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(View)
            .ToListAsync(cancellationToken);
        return new PagedResult<PayoutView>(items, total, page, pageSize);
    }

    public async Task<Result<PayoutView>> PayoutAsync(int id, CancellationToken cancellationToken = default)
    {
        var payout = await db.TeacherPayouts.AsNoTracking().Where(p => p.Id == id).Select(View).FirstOrDefaultAsync(cancellationToken);
        return payout is null ? Result<PayoutView>.NotFound() : Result<PayoutView>.Ok(payout);
    }

    public async Task<Result<PayoutView>> PayAsync(PayoutInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await books.WriteAsync("id", ct => PayLockedAsync(input, actor, ct), cancellationToken);
            }
            catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception))
            {
                // Another payout took the number at the same moment; take the next one.
                db.ChangeTracker.Clear();
                if (attempt == Attempts)
                {
                    return Result<PayoutView>.Conflict("id", ErrorCodes.Busy);
                }
            }
        }
    }

    private async Task<Result<PayoutView>> PayLockedAsync(PayoutInput input, Actor actor, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        var teacher = await db.Teachers.Where(t => t.Id == input.TeacherId).Select(t => new { t.Id, t.FullName }).FirstOrDefaultAsync(cancellationToken);
        if (teacher is null)
        {
            errors.Add("teacherId", ErrorCodes.NotFound);
        }

        var latestMonth = Months.Start(clock.Today).AddMonths(1);
        if (!Months.IsMonthStart(input.Month) || input.Month < Months.Earliest || input.Month > latestMonth)
        {
            errors.Add("month", ErrorCodes.OutOfRange);
        }

        if (input.AmountPiasters is <= 0 or > TeacherPayout.MaxAmountPiasters)
        {
            errors.Add("amountPiasters", ErrorCodes.OutOfRange);
        }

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

        var notes = Input.OptionalText(input.Notes, TeacherPayout.NotesMaxLength, "notes", errors);
        if (errors.Any)
        {
            return Result<PayoutView>.Invalid(errors);
        }

        if (await limits.RefusalAsync(LimitKeys.Payouts, 1, cancellationToken) is { } refusal)
        {
            return Result<PayoutView>.LimitReached(refusal);
        }

        var last = await db.TeacherPayouts.MaxAsync(p => (int?)p.Number, cancellationToken) ?? 0;
        var payout = new TeacherPayout
        {
            Number = last + 1,
            TeacherId = teacher!.Id,
            Month = input.Month,
            AmountPiasters = input.AmountPiasters,
            PaidOn = paidOn,
            Notes = notes,
            RecordedByUserId = actor.UserId,
            RecordedByName = Truncate(actor.Name),
        };
        db.TeacherPayouts.Add(payout);
        audit.Record(AuditActions.PayoutCreated, "payout", payout.Number,
            new { payout.TeacherId, Teacher = teacher.FullName, Month = Months.Format(payout.Month), payout.AmountPiasters, payout.PaidOn });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return await PayoutAsync(payout.Id, cancellationToken);
    }

    public async Task<Result<PayoutView>> VoidPayoutAsync(int id, VoidInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);
        return await books.WriteAsync("id", ct => VoidPayoutLockedAsync(id, input, actor, ct), cancellationToken);
    }

    private async Task<Result<PayoutView>> VoidPayoutLockedAsync(int id, VoidInput input, Actor actor, CancellationToken cancellationToken)
    {
        var payout = await db.TeacherPayouts.Include(p => p.Teacher).FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (payout is null)
        {
            return Result<PayoutView>.NotFound();
        }

        var errors = new ValidationErrors();
        var reason = Input.RequiredText(input.Reason, TeacherPayout.VoidReasonMaxLength, "reason", errors);
        if (errors.Any)
        {
            return Result<PayoutView>.Invalid(errors);
        }

        if (payout.IsVoided)
        {
            return Result<PayoutView>.Conflict("id", ErrorCodes.AlreadyVoided);
        }

        if (await books.IsClosedAsync(payout.PaidOn, cancellationToken))
        {
            return Result<PayoutView>.Conflict("id", ErrorCodes.MonthClosed);
        }

        payout.VoidedAtUtc = DateTime.UtcNow;
        payout.VoidedByUserId = actor.UserId;
        payout.VoidedByName = Truncate(actor.Name);
        payout.VoidReason = reason;
        audit.Record(AuditActions.PayoutVoided, "payout", payout.Number,
            new { payout.TeacherId, Teacher = payout.Teacher!.FullName, Month = Months.Format(payout.Month), payout.AmountPiasters, Reason = reason });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return await PayoutAsync(id, cancellationToken);
    }

    private static readonly System.Linq.Expressions.Expression<Func<TeacherPayout, PayoutView>> View = p => new PayoutView(
        p.Id, p.Number, p.TeacherId, p.Teacher!.FullName, p.Month, p.AmountPiasters, p.PaidOn, p.Notes, p.RecordedByName,
        p.CreatedAtUtc, p.VoidedAtUtc != null, p.VoidedAtUtc, p.VoidedByName, p.VoidReason);

    private static string Truncate(string name) =>
        name.Length <= TeacherPayout.UserNameMaxLength ? name : name[..TeacherPayout.UserNameMaxLength];
}
