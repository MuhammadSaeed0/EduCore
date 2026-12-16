using EduCore.Infrastructure.Limits;
using EduCore.Domain.Academics;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Academics;

public sealed record GradeView(int Id, string Name, int SortOrder, bool IsActive);

public sealed record SubjectView(int Id, string Name, bool IsActive);

/// <summary>The centre's own lists of grades and subjects.</summary>
public sealed class CatalogService(EduCoreDbContext db, LimitService limits)
{
    public const int MaxSortOrder = 10_000;

    public async Task<IReadOnlyList<GradeView>> ListGradesAsync(bool includeArchived, CancellationToken cancellationToken = default) =>
        await db.Grades.AsNoTracking()
            .Where(g => includeArchived || g.IsActive)
            .OrderBy(g => g.SortOrder).ThenBy(g => g.Name)
            .Select(g => new GradeView(g.Id, g.Name, g.SortOrder, g.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<Result<GradeView>> SaveGradeAsync(int? id, string? name, int sortOrder, CancellationToken cancellationToken = default)
    {
        var errors = new ValidationErrors();
        var cleanName = Input.RequiredText(name, Grade.NameMaxLength, "name", errors);
        if (sortOrder is < 0 or > MaxSortOrder)
        {
            errors.Add("sortOrder", ErrorCodes.OutOfRange);
        }

        if (errors.Any)
        {
            return Result<GradeView>.Invalid(errors);
        }

        Grade? grade;
        if (id is null)
        {
            if (await limits.RefusalAsync(LimitKeys.Grades, 1, cancellationToken) is { } refusal)
            {
                return Result<GradeView>.LimitReached(refusal);
            }

            grade = new Grade();
            db.Grades.Add(grade);
        }
        else
        {
            grade = await db.Grades.FirstOrDefaultAsync(g => g.Id == id, cancellationToken);
            if (grade is null)
            {
                return Result<GradeView>.NotFound();
            }
        }

        if (await db.Grades.AnyAsync(g => g.Name == cleanName && g.Id != grade.Id, cancellationToken))
        {
            return Result<GradeView>.Conflict("name", ErrorCodes.Duplicate);
        }

        grade.Name = cleanName;
        grade.SortOrder = sortOrder;
        if (!await TrySaveAsync(cancellationToken))
        {
            return Result<GradeView>.Conflict("name", ErrorCodes.Duplicate);
        }

        return Result<GradeView>.Ok(new GradeView(grade.Id, grade.Name, grade.SortOrder, grade.IsActive));
    }

    public async Task<Result<GradeView>> SetGradeActiveAsync(int id, bool active, CancellationToken cancellationToken = default)
    {
        var grade = await db.Grades.FirstOrDefaultAsync(g => g.Id == id, cancellationToken);
        if (grade is null)
        {
            return Result<GradeView>.NotFound();
        }

        grade.IsActive = active;
        await db.SaveChangesAsync(cancellationToken);
        return Result<GradeView>.Ok(new GradeView(grade.Id, grade.Name, grade.SortOrder, grade.IsActive));
    }

    public async Task<IReadOnlyList<SubjectView>> ListSubjectsAsync(bool includeArchived, CancellationToken cancellationToken = default) =>
        await db.Subjects.AsNoTracking()
            .Where(s => includeArchived || s.IsActive)
            .OrderBy(s => s.Name)
            .Select(s => new SubjectView(s.Id, s.Name, s.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<Result<SubjectView>> SaveSubjectAsync(int? id, string? name, CancellationToken cancellationToken = default)
    {
        var errors = new ValidationErrors();
        var cleanName = Input.RequiredText(name, Subject.NameMaxLength, "name", errors);
        if (errors.Any)
        {
            return Result<SubjectView>.Invalid(errors);
        }

        Subject? subject;
        if (id is null)
        {
            if (await limits.RefusalAsync(LimitKeys.Subjects, 1, cancellationToken) is { } refusal)
            {
                return Result<SubjectView>.LimitReached(refusal);
            }

            subject = new Subject();
            db.Subjects.Add(subject);
        }
        else
        {
            subject = await db.Subjects.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
            if (subject is null)
            {
                return Result<SubjectView>.NotFound();
            }
        }

        if (await db.Subjects.AnyAsync(s => s.Name == cleanName && s.Id != subject.Id, cancellationToken))
        {
            return Result<SubjectView>.Conflict("name", ErrorCodes.Duplicate);
        }

        subject.Name = cleanName;
        if (!await TrySaveAsync(cancellationToken))
        {
            return Result<SubjectView>.Conflict("name", ErrorCodes.Duplicate);
        }

        return Result<SubjectView>.Ok(new SubjectView(subject.Id, subject.Name, subject.IsActive));
    }

    public async Task<Result<SubjectView>> SetSubjectActiveAsync(int id, bool active, CancellationToken cancellationToken = default)
    {
        var subject = await db.Subjects.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (subject is null)
        {
            return Result<SubjectView>.NotFound();
        }

        subject.IsActive = active;
        await db.SaveChangesAsync(cancellationToken);
        return Result<SubjectView>.Ok(new SubjectView(subject.Id, subject.Name, subject.IsActive));
    }

    private async Task<bool> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            return false;
        }
    }
}
