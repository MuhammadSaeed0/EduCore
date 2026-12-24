using EduCore.Infrastructure.Limits;
using EduCore.Domain.Academics;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Academics;

public sealed record TeacherInput(string? FullName, string? Phone, string? Notes);

public sealed record TeacherView(int Id, string FullName, string? Phone, string? Notes, bool IsActive);

public sealed class TeacherService(EduCoreDbContext db, LimitService limits, AuditLog audit, TeacherAccountService accounts)
{
    public async Task<IReadOnlyList<TeacherView>> ListAsync(bool includeArchived, CancellationToken cancellationToken = default) =>
        await db.Teachers.AsNoTracking()
            .Where(t => includeArchived || t.IsActive)
            .OrderBy(t => t.FullName)
            .Select(t => new TeacherView(t.Id, t.FullName, t.Phone, t.Notes, t.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<Result<TeacherView>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var teacher = await db.Teachers.AsNoTracking()
            .Where(t => t.Id == id)
            .Select(t => new TeacherView(t.Id, t.FullName, t.Phone, t.Notes, t.IsActive))
            .FirstOrDefaultAsync(cancellationToken);
        return teacher is null ? Result<TeacherView>.NotFound() : Result<TeacherView>.Ok(teacher);
    }

    public async Task<Result<TeacherView>> SaveAsync(int? id, TeacherInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var fullName = Input.RequiredText(input.FullName, Teacher.FullNameMaxLength, "fullName", errors);
        var phone = Input.OptionalPhone(input.Phone, "phone", errors);
        var notes = Input.OptionalText(input.Notes, Teacher.NotesMaxLength, "notes", errors);
        if (errors.Any)
        {
            return Result<TeacherView>.Invalid(errors);
        }

        Teacher? teacher;
        if (id is null)
        {
            if (await limits.RefusalAsync(LimitKeys.Teachers, 1, cancellationToken) is { } refusal)
            {
                return Result<TeacherView>.LimitReached(refusal);
            }

            var created = await audit.AddAsync(
                () => new Teacher { FullName = fullName, Phone = phone, Notes = notes },
                AuditActions.TeacherCreated, "teacher", t => t.Id, t => new { Name = t.FullName },
                cancellationToken);
            return Result<TeacherView>.Ok(new TeacherView(created.Id, created.FullName, created.Phone, created.Notes, created.IsActive));
        }
        else
        {
            teacher = await db.Teachers.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
            if (teacher is null)
            {
                return Result<TeacherView>.NotFound();
            }
        }

        teacher.FullName = fullName;
        teacher.Phone = phone;
        teacher.Notes = notes;
        await db.SaveChangesAsync(cancellationToken);
        return Result<TeacherView>.Ok(new TeacherView(teacher.Id, teacher.FullName, teacher.Phone, teacher.Notes, teacher.IsActive));
    }

    public async Task<Result<TeacherView>> SetActiveAsync(int id, bool active, CancellationToken cancellationToken = default)
    {
        var teacher = await db.Teachers.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        if (teacher is null)
        {
            return Result<TeacherView>.NotFound();
        }

        teacher.IsActive = active;
        await db.SaveChangesAsync(cancellationToken);
        if (!active)
        {
            // An archived teacher's own account stops working at once.
            await accounts.DeactivateForArchivedTeacherAsync(id, cancellationToken);
        }

        return Result<TeacherView>.Ok(new TeacherView(teacher.Id, teacher.FullName, teacher.Phone, teacher.Notes, teacher.IsActive));
    }
}
