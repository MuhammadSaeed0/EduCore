using EduCore.Domain.Academics;
using EduCore.Domain.Billing;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Billing;

/// <summary>The centre's siblings discount, as read and as set. A null kind means no rule.</summary>
public sealed record SiblingDiscountRule(
    SiblingDiscountKind? Kind, int? PercentBasisPoints = null, int? AmountPiasters = null, bool AllSiblings = false)
{
    public const int MaxBasisPoints = 10_000;

    /// <summary>What the rule takes off a fee: shares are rounded down, and never more than the fee.</summary>
    public int Of(int feePiasters) => Kind switch
    {
        SiblingDiscountKind.Percentage => (int)((long)feePiasters * (PercentBasisPoints ?? 0) / MaxBasisPoints),
        SiblingDiscountKind.Fixed => Math.Min(feePiasters, AmountPiasters ?? 0),
        _ => 0,
    };
}

public sealed record SiblingDiscountStudentInput(bool Excluded);

public sealed record MatchedSibling(int StudentId, string FullName);

/// <summary>How the rule sees one student this month, so a wrong match can be spotted.</summary>
/// <param name="Applies">A charge made for this month would get the discount.</param>
/// <param name="Excluded">A manager took the student out of the rule.</param>
/// <param name="Matched">The other students the rule counts as this one's family, first to last.</param>
public sealed record SiblingDiscountNotice(SiblingDiscountRule Rule, bool Applies, bool Excluded, IReadOnlyList<MatchedSibling> Matched);

/// <summary>
/// The siblings discount (managers). Siblings are active students with the same guardian phone
/// who are in an active group during the month; the one added to the centre first is the first.
/// The rule is applied when a month's charges are made and never touches a charge that exists.
/// </summary>
public sealed class SiblingDiscountService(EduCoreDbContext db, ITenantContext tenant, CentreClock clock, AuditLog audit)
{
    /// <summary>What the charge shows as the reason for its discount.</summary>
    public const string Reason = "خصم إخوة";

    public async Task<SiblingDiscountRule> GetAsync(CancellationToken cancellationToken = default)
    {
        var centreId = tenant.CentreId;
        var row = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new { c.SiblingDiscountKind, c.SiblingDiscountValue, c.SiblingDiscountForAll })
            .FirstAsync(cancellationToken);
        return View(row.SiblingDiscountKind, row.SiblingDiscountValue, row.SiblingDiscountForAll);
    }

    public async Task<Result<SiblingDiscountRule>> SetAsync(SiblingDiscountRule input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        int? value = null;
        switch (input.Kind)
        {
            case null:
                break;
            case SiblingDiscountKind.Percentage:
                value = Check(input.PercentBasisPoints, SiblingDiscountRule.MaxBasisPoints, "percentBasisPoints", errors);
                break;
            case SiblingDiscountKind.Fixed:
                value = Check(input.AmountPiasters, Group.MaxMonthlyFeePiasters, "amountPiasters", errors);
                break;
            default:
                errors.Add("kind", ErrorCodes.OutOfRange);
                break;
        }

        if (errors.Any)
        {
            return Result<SiblingDiscountRule>.Invalid(errors);
        }

        var forAll = input.Kind is not null && input.AllSiblings;
        var centreId = tenant.CentreId;
        var centre = await db.Centres.FirstAsync(c => c.Id == centreId, cancellationToken);
        var rule = View(input.Kind, value, forAll);
        if (View(centre.SiblingDiscountKind, centre.SiblingDiscountValue, centre.SiblingDiscountForAll) != rule)
        {
            centre.SiblingDiscountKind = input.Kind;
            centre.SiblingDiscountValue = value;
            centre.SiblingDiscountForAll = forAll;
            audit.Record(AuditActions.SiblingDiscountSet, "Centre", centreId, rule);
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result<SiblingDiscountRule>.Ok(rule);
    }

    /// <summary>Takes a student out of the rule, or back in.</summary>
    public async Task<Result<SiblingDiscountStudentInput>> SetStudentAsync(
        int studentId, SiblingDiscountStudentInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var student = await db.Students.FirstOrDefaultAsync(s => s.Id == studentId, cancellationToken);
        if (student is null)
        {
            return Result<SiblingDiscountStudentInput>.NotFound();
        }

        if (student.SiblingDiscountExcluded != input.Excluded)
        {
            student.SiblingDiscountExcluded = input.Excluded;
            audit.Record(AuditActions.SiblingDiscountStudentSet, "student", student.Id, new { Name = student.FullName, input.Excluded });
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result<SiblingDiscountStudentInput>.Ok(input);
    }

    /// <summary>The students whose charges in the month get the discount (none without a rule).</summary>
    internal async Task<IReadOnlySet<int>> DiscountedAsync(SiblingDiscountRule rule, DateOnly month, CancellationToken cancellationToken)
    {
        if (rule.Kind is null)
        {
            return new HashSet<int>();
        }

        // The whole family is ranked, those already charged included, so making a month again
        // never turns the second sibling into the first.
        var members = await Members(month).Select(s => new { s.Id, s.GuardianPhone }).ToListAsync(cancellationToken);
        return members
            .GroupBy(s => s.GuardianPhone, StringComparer.Ordinal)
            .Where(family => family.Count() > 1)
            .SelectMany(family => family.OrderBy(s => s.Id).Skip(rule.AllSiblings ? 0 : 1))
            .Select(s => s.Id)
            .ToHashSet();
    }

    /// <summary>What to show on the student's page; null when there is no rule.</summary>
    public async Task<SiblingDiscountNotice?> NoticeAsync(int studentId, CancellationToken cancellationToken = default)
    {
        var rule = await GetAsync(cancellationToken);
        if (rule.Kind is null)
        {
            return null;
        }

        var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId)
            .Select(s => new { s.GuardianPhone, s.SiblingDiscountExcluded })
            .FirstOrDefaultAsync(cancellationToken);
        if (student is null || student.SiblingDiscountExcluded || student.GuardianPhone is null)
        {
            return new SiblingDiscountNotice(rule, false, student?.SiblingDiscountExcluded ?? false, []);
        }

        var family = await Members(Months.Start(clock.Today))
            .Where(s => s.GuardianPhone == student.GuardianPhone)
            .OrderBy(s => s.Id)
            .Select(s => new MatchedSibling(s.Id, s.FullName))
            .ToListAsync(cancellationToken);
        var position = family.FindIndex(s => s.StudentId == studentId);
        var applies = family.Count > 1 && position >= (rule.AllSiblings ? 0 : 1);
        return new SiblingDiscountNotice(rule, applies, false, position < 0 ? [] : [.. family.Where(s => s.StudentId != studentId)]);
    }

    /// <summary>The students the rule counts in the month.</summary>
    private IQueryable<Domain.Students.Student> Members(DateOnly month)
    {
        var inActiveGroup = db.Enrollments.AsNoTracking()
            .Where(Membership.DuringMonth(month))
            .Where(e => e.Group!.IsActive)
            .Select(e => e.StudentId);
        return db.Students.AsNoTracking()
            .Where(s => s.IsActive && !s.SiblingDiscountExcluded && s.GuardianPhone != null && inActiveGroup.Contains(s.Id));
    }

    private static int? Check(int? value, int max, string field, ValidationErrors errors)
    {
        if (value is null)
        {
            errors.Add(field, ErrorCodes.Required);
        }
        else if (value < 1 || value > max)
        {
            errors.Add(field, ErrorCodes.OutOfRange);
        }

        return value;
    }

    private static SiblingDiscountRule View(SiblingDiscountKind? kind, int? value, bool forAll) => new(
        kind,
        kind == SiblingDiscountKind.Percentage ? value : null,
        kind == SiblingDiscountKind.Fixed ? value : null,
        forAll);
}
