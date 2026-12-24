using EduCore.Infrastructure.Limits;
using EduCore.Domain.Exams;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Exams;

public sealed record ExamInput(int? GroupId, string? Title, DateOnly? HeldOn, decimal? MaxScore);

/// <param name="TeacherId">Only exams of this teacher's groups (a teacher's own list).</param>
public sealed record ExamQuery(int? GroupId, int Page = 1, int PageSize = ExamQuery.DefaultPageSize, int? TeacherId = null)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;
}

/// <summary>An exam with how it went: <see cref="Average"/> is over the students who sat it.</summary>
public sealed record ExamSummary(
    int Id,
    int GroupId,
    string GroupName,
    string Title,
    DateOnly HeldOn,
    decimal MaxScore,
    int Sat,
    int Absent,
    decimal? Average);

public sealed record ExamSheetRow(int StudentId, string StudentName, decimal? Score, bool IsAbsent);

/// <summary>The exam and one row per student who can have a result; a row with neither score nor absence has none yet.</summary>
public sealed record ExamSheet(
    int Id,
    int GroupId,
    string GroupName,
    string Title,
    DateOnly HeldOn,
    decimal MaxScore,
    IReadOnlyList<ExamSheetRow> Students);

public sealed record ExamResultInput(int StudentId, decimal? Score, bool IsAbsent);

public sealed record ExamResultsInput(IReadOnlyList<ExamResultInput>? Results);

public sealed record StudentExamItem(
    int ExamId,
    int GroupId,
    string GroupName,
    string Title,
    DateOnly HeldOn,
    decimal MaxScore,
    decimal? Score,
    bool IsAbsent);

/// <summary>
/// Exams per group and their results. Students who were in the group on the exam day
/// (<see cref="Membership.OnDay"/>) can have a result, and only once the day has come.
/// </summary>
public sealed class ExamService(EduCoreDbContext db, CentreClock clock, AuditLog audit, LimitService limits)
{
    public const int MaxListed = 200;
    private const int Attempts = 3;

    public async Task<PagedResult<ExamSummary>> ListAsync(ExamQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = Math.Clamp(query.Page, 1, StudentQuery.MaxPage);
        var pageSize = Math.Clamp(query.PageSize, 1, ExamQuery.MaxPageSize);
        var exams = db.Exams.AsNoTracking();
        if (query.GroupId is { } groupId)
        {
            exams = exams.Where(e => e.GroupId == groupId);
        }

        if (query.TeacherId is { } teacherId)
        {
            exams = exams.Where(e => e.Group!.TeacherId == teacherId);
        }

        var total = await exams.CountAsync(cancellationToken);
        var items = await exams
            .OrderByDescending(e => e.HeldOn).ThenByDescending(e => e.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new ExamSummary(
                e.Id,
                e.GroupId,
                e.Group!.Name,
                e.Title,
                e.HeldOn,
                e.MaxScore,
                e.Results.Count(r => !r.IsAbsent),
                e.Results.Count(r => r.IsAbsent),
                e.Results.Where(r => !r.IsAbsent).Average(r => r.Score)))
            .ToListAsync(cancellationToken);
        return new PagedResult<ExamSummary>(items.Select(Rounded).ToList(), total, page, pageSize);
    }

    public async Task<Result<ExamSheet>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var exam = await db.Exams.AsNoTracking()
            .Where(e => e.Id == id)
            .Select(e => new
            {
                e.Id,
                e.GroupId,
                GroupName = e.Group!.Name,
                e.Title,
                e.HeldOn,
                e.MaxScore,
                Results = e.Results.Select(r => new { r.StudentId, r.Score, r.IsAbsent }).ToList(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (exam is null)
        {
            return Result<ExamSheet>.NotFound();
        }

        // Members on the day, plus anyone already marked (e.g. an enrollment changed afterwards).
        var memberIds = await db.Enrollments.Where(e => e.GroupId == exam.GroupId).Where(Membership.OnDay(exam.HeldOn))
            .Select(e => e.StudentId)
            .ToListAsync(cancellationToken);
        var marked = exam.Results.ToDictionary(r => r.StudentId);
        var ids = memberIds.Concat(marked.Keys).Distinct().ToList();
        var students = await db.Students.AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .OrderBy(s => s.FullName).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.FullName })
            .ToListAsync(cancellationToken);

        var rows = students
            .Select(s => marked.TryGetValue(s.Id, out var r)
                ? new ExamSheetRow(s.Id, s.FullName, r.Score, r.IsAbsent)
                : new ExamSheetRow(s.Id, s.FullName, null, false))
            .ToList();
        return Result<ExamSheet>.Ok(new ExamSheet(exam.Id, exam.GroupId, exam.GroupName, exam.Title, exam.HeldOn, exam.MaxScore, rows));
    }

    public async Task<Result<ExamSheet>> CreateAsync(ExamInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var title = Input.RequiredText(input.Title, Exam.TitleMaxLength, "title", errors);
        var heldOn = HeldOn(input.HeldOn, errors);
        var maxScore = MaxScore(input.MaxScore, errors);

        var group = input.GroupId is { } groupId
            ? await db.Groups.Where(g => g.Id == groupId).Select(g => new { g.Id, g.Name, g.IsActive }).FirstOrDefaultAsync(cancellationToken)
            : null;
        if (input.GroupId is null)
        {
            errors.Add("groupId", ErrorCodes.Required);
        }
        else if (group is null)
        {
            errors.Add("groupId", ErrorCodes.NotFound);
        }
        else if (!group.IsActive)
        {
            errors.Add("groupId", ErrorCodes.Archived);
        }

        if (errors.Any)
        {
            return Result<ExamSheet>.Invalid(errors);
        }

        if (await limits.RefusalAsync(LimitKeys.Exams, 1, cancellationToken) is { } refusal)
        {
            return Result<ExamSheet>.LimitReached(refusal);
        }

        // The audit entry names the exam by its id, so the exam is saved first, in the same transaction.
        var exam = new Exam { GroupId = group!.Id, Title = title, HeldOn = heldOn, MaxScore = maxScore };
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            exam.Id = 0;
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            db.Exams.Add(exam);
            await db.SaveChangesAsync(cancellationToken);
            audit.Record(AuditActions.ExamCreated, "exam", exam.Id,
                new { Group = group.Name, Title = title, HeldOn = heldOn, MaxScore = maxScore });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });

        db.ChangeTracker.Clear();
        return await GetAsync(exam.Id, cancellationToken);
    }

    /// <summary>Changes the title, day or full mark; the group stays.</summary>
    public async Task<Result<ExamSheet>> UpdateAsync(int id, ExamInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var exam = await db.Exams.Include(e => e.Group).FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (exam is null)
        {
            return Result<ExamSheet>.NotFound();
        }

        var errors = new ValidationErrors();
        var title = Input.RequiredText(input.Title, Exam.TitleMaxLength, "title", errors);
        var heldOn = HeldOn(input.HeldOn, errors);
        var maxScore = MaxScore(input.MaxScore, errors);
        if (input.GroupId is { } groupId && groupId != exam.GroupId)
        {
            errors.Add("groupId", ErrorCodes.OutOfRange);
        }

        if (input.MaxScore is not null && maxScore is > 0 and <= Exam.MaxMaxScore && await db.ExamResults.AnyAsync(r => r.ExamId == id && r.Score > maxScore, cancellationToken))
        {
            errors.Add("maxScore", ErrorCodes.BelowScores);
        }

        if (heldOn > clock.Today && await db.ExamResults.AnyAsync(r => r.ExamId == id, cancellationToken))
        {
            errors.Add("heldOn", ErrorCodes.InFuture);
        }

        if (errors.Any)
        {
            return Result<ExamSheet>.Invalid(errors);
        }

        exam.Title = title;
        exam.HeldOn = heldOn;
        exam.MaxScore = maxScore;
        audit.Record(AuditActions.ExamUpdated, "exam", exam.Id,
            new { Group = exam.Group!.Name, Title = title, HeldOn = heldOn, MaxScore = maxScore });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Deletes the exam with its results.</summary>
    public async Task<Result<bool>> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        var exam = await db.Exams.Include(e => e.Group).Include(e => e.Results).FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (exam is null)
        {
            return Result<bool>.NotFound();
        }

        audit.Record(AuditActions.ExamDeleted, "exam", exam.Id,
            new { Group = exam.Group!.Name, exam.Title, exam.HeldOn, Results = exam.Results.Count });
        db.ExamResults.RemoveRange(exam.Results);
        db.Exams.Remove(exam);
        await db.SaveChangesAsync(cancellationToken);
        return Result<bool>.Ok(true);
    }

    /// <summary>Replaces the exam's results: students left out of <paramref name="input"/> lose theirs.</summary>
    public async Task<Result<ExamSheet>> SaveResultsAsync(int id, ExamResultsInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        for (var attempt = 1; ; attempt++)
        {
            var result = await TrySaveResultsAsync(id, input, cancellationToken);
            if (result is not null)
            {
                return result;
            }

            // Someone else saved the same sheet at the same moment: start again on top of theirs.
            db.ChangeTracker.Clear();
            if (attempt == Attempts)
            {
                return Result<ExamSheet>.Conflict("results", ErrorCodes.Busy);
            }
        }
    }

    /// <summary>One attempt at <see cref="SaveResultsAsync"/>; null when a concurrent save got in first.</summary>
    private async Task<Result<ExamSheet>?> TrySaveResultsAsync(int id, ExamResultsInput input, CancellationToken cancellationToken)
    {
        var exam = await db.Exams.Include(e => e.Group).Include(e => e.Results).FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (exam is null)
        {
            return Result<ExamSheet>.NotFound();
        }

        var errors = new ValidationErrors();
        if (exam.HeldOn > clock.Today)
        {
            errors.Add("heldOn", ErrorCodes.InFuture);
        }

        var results = input.Results ?? [];
        if (results.Select(r => r.StudentId).Distinct().Count() != results.Count)
        {
            errors.Add("results", ErrorCodes.Duplicated);
        }

        if (results.Any(r => r.IsAbsent ? r.Score is not null : r.Score is not { } score || !ValidScore(score, exam.MaxScore)))
        {
            errors.Add("results", ErrorCodes.OutOfRange);
        }

        // Members on the day, or students who already have a result.
        var requested = results.Select(r => r.StudentId).ToList();
        var members = await db.Enrollments.Where(e => e.GroupId == exam.GroupId && requested.Contains(e.StudentId))
            .Where(Membership.OnDay(exam.HeldOn))
            .Select(e => e.StudentId)
            .ToListAsync(cancellationToken);
        if (requested.Except(members).Except(exam.Results.Select(r => r.StudentId)).Any())
        {
            errors.Add("results", ErrorCodes.NotEnrolled);
        }

        if (errors.Any)
        {
            return Result<ExamSheet>.Invalid(errors);
        }

        var wanted = results.ToDictionary(r => r.StudentId);
        foreach (var result in exam.Results.ToList())
        {
            if (wanted.Remove(result.StudentId, out var row))
            {
                result.Score = row.Score;
                result.IsAbsent = row.IsAbsent;
            }
            else
            {
                db.ExamResults.Remove(result);
            }
        }

        foreach (var row in wanted.Values)
        {
            exam.Results.Add(new ExamResult { StudentId = row.StudentId, Score = row.Score, IsAbsent = row.IsAbsent });
        }

        audit.Record(AuditActions.ExamResultsSaved, "exam", exam.Id,
            new { Group = exam.Group!.Name, exam.Title, Sat = results.Count(r => !r.IsAbsent), Absent = results.Count(r => r.IsAbsent) });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (DbErrors.IsRace(exception))
        {
            return null;
        }

        db.ChangeTracker.Clear();
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>A student's results, newest first (at most <see cref="MaxListed"/>).</summary>
    public async Task<Result<IReadOnlyList<StudentExamItem>>> ForStudentAsync(int studentId, CancellationToken cancellationToken = default)
    {
        if (!await db.Students.AnyAsync(s => s.Id == studentId, cancellationToken))
        {
            return Result<IReadOnlyList<StudentExamItem>>.NotFound();
        }

        var items = await db.ExamResults.AsNoTracking()
            .Where(r => r.StudentId == studentId)
            .OrderByDescending(r => r.Exam!.HeldOn).ThenByDescending(r => r.ExamId)
            .Take(MaxListed)
            .Select(r => new StudentExamItem(
                r.ExamId, r.Exam!.GroupId, r.Exam.Group!.Name, r.Exam.Title, r.Exam.HeldOn, r.Exam.MaxScore, r.Score, r.IsAbsent))
            .ToListAsync(cancellationToken);
        return Result<IReadOnlyList<StudentExamItem>>.Ok(items);
    }

    private static bool HasTwoDecimals(decimal value) => decimal.Round(value, 2) == value;

    private static bool ValidScore(decimal score, decimal maxScore) => score >= 0 && score <= maxScore && HasTwoDecimals(score);

    private static ExamSummary Rounded(ExamSummary summary) =>
        summary.Average is { } average ? summary with { Average = decimal.Round(average, 2) } : summary;

    private DateOnly HeldOn(DateOnly? value, ValidationErrors errors)
    {
        if (value is not { } day)
        {
            errors.Add("heldOn", ErrorCodes.Required);
            return default;
        }

        // Exams can be set up ahead, but not more than a year ahead.
        if (day < Months.Earliest || day > clock.Today.AddYears(1))
        {
            errors.Add("heldOn", ErrorCodes.OutOfRange);
        }

        return day;
    }

    private static decimal MaxScore(decimal? value, ValidationErrors errors)
    {
        if (value is not { } max)
        {
            errors.Add("maxScore", ErrorCodes.Required);
            return 0;
        }

        if (max <= 0 || max > Exam.MaxMaxScore || !HasTwoDecimals(max))
        {
            errors.Add("maxScore", ErrorCodes.OutOfRange);
        }

        return max;
    }
}
