using EduCore.Infrastructure.Limits;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Students;

public sealed record EnrollmentView(int Id, int StudentId, string StudentName, string? StudentPhone, DateOnly EnrolledOn, DateOnly? LeftOn);

public sealed class EnrollmentService(EduCoreDbContext db, CentreClock clock, AuditLog audit, LimitService limits)
{
    public async Task<Result<IReadOnlyList<EnrollmentView>>> ListForGroupAsync(int groupId, bool includeEnded, CancellationToken cancellationToken = default)
    {
        if (!await db.Groups.AnyAsync(g => g.Id == groupId, cancellationToken))
        {
            return Result<IReadOnlyList<EnrollmentView>>.NotFound();
        }

        var items = await db.Enrollments.AsNoTracking()
            .Where(e => e.GroupId == groupId && (includeEnded || e.LeftOn == null))
            .OrderBy(e => e.LeftOn != null).ThenBy(e => e.Student!.FullName)
            .Select(e => new EnrollmentView(e.Id, e.StudentId, e.Student!.FullName, e.Student.Phone, e.EnrolledOn, e.LeftOn))
            .ToListAsync(cancellationToken);
        return Result<IReadOnlyList<EnrollmentView>>.Ok(items);
    }

    public async Task<Result<EnrollmentView>> EnrollAsync(int groupId, int studentId, DateOnly? enrolledOn, CancellationToken cancellationToken = default)
    {
        var groupActive = await db.Groups.Where(g => g.Id == groupId).Select(g => (bool?)g.IsActive).FirstOrDefaultAsync(cancellationToken);
        if (groupActive is null)
        {
            return Result<EnrollmentView>.NotFound();
        }

        var errors = new ValidationErrors();
        if (groupActive == false)
        {
            errors.Add("groupId", ErrorCodes.Archived);
        }

        // Looked up through the centre filter: a student of another centre is "not found".
        var student = await db.Students.AsNoTracking()
            .Where(s => s.Id == studentId)
            .Select(s => new { s.FullName, s.Phone, s.IsActive })
            .FirstOrDefaultAsync(cancellationToken);
        if (student is null)
        {
            errors.Add("studentId", ErrorCodes.NotFound);
        }
        else if (!student.IsActive)
        {
            errors.Add("studentId", ErrorCodes.Archived);
        }

        if (errors.Any)
        {
            return Result<EnrollmentView>.Invalid(errors);
        }

        if (await db.Enrollments.AnyAsync(e => e.GroupId == groupId && e.StudentId == studentId && e.LeftOn == null, cancellationToken))
        {
            return Result<EnrollmentView>.Conflict("studentId", ErrorCodes.AlreadyEnrolled);
        }

        if (await limits.RefusalAsync(LimitKeys.Enrollments, 1, cancellationToken) is { } refusal)
        {
            return Result<EnrollmentView>.LimitReached(refusal);
        }

        var day = enrolledOn ?? clock.Today;
        var groupName = await db.Groups.Where(g => g.Id == groupId).Select(g => g.Name).FirstAsync(cancellationToken);
        Enrollment enrollment;
        try
        {
            enrollment = await audit.AddAsync(
                () => new Enrollment { GroupId = groupId, StudentId = studentId, EnrolledOn = day },
                AuditActions.Enrolled, "enrollment", e => e.Id,
                e => new { StudentName = student!.FullName, Group = groupName, e.EnrolledOn },
                cancellationToken);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            return Result<EnrollmentView>.Conflict("studentId", ErrorCodes.AlreadyEnrolled);
        }

        return Result<EnrollmentView>.Ok(new EnrollmentView(
            enrollment.Id, studentId, student!.FullName, student.Phone, enrollment.EnrolledOn, null));
    }

    public async Task<Result<EnrollmentView>> EndAsync(int groupId, int enrollmentId, DateOnly? leftOn, CancellationToken cancellationToken = default)
    {
        var enrollment = await db.Enrollments
            .Include(e => e.Student)
            .FirstOrDefaultAsync(e => e.Id == enrollmentId && e.GroupId == groupId, cancellationToken);
        if (enrollment is null)
        {
            return Result<EnrollmentView>.NotFound();
        }

        if (enrollment.LeftOn is not null)
        {
            return Result<EnrollmentView>.Conflict("enrollmentId", ErrorCodes.AlreadyEnded);
        }

        var end = leftOn ?? clock.Today;
        if (end < enrollment.EnrolledOn)
        {
            return Result<EnrollmentView>.Invalid("leftOn", ErrorCodes.BeforeStart);
        }

        enrollment.LeftOn = end;
        audit.Record(AuditActions.EnrollmentEnded, "enrollment", enrollment.Id,
            new { enrollment.GroupId, enrollment.StudentId, StudentName = enrollment.Student!.FullName, LeftOn = end });
        await db.SaveChangesAsync(cancellationToken);
        return Result<EnrollmentView>.Ok(new EnrollmentView(
            enrollment.Id, enrollment.StudentId, enrollment.Student!.FullName, enrollment.Student.Phone, enrollment.EnrolledOn, enrollment.LeftOn));
    }
}
