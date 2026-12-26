using System.Globalization;
using EduCore.Infrastructure.Limits;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Students;

public sealed record EnrollmentView(int Id, int StudentId, string StudentName, string? StudentPhone, DateOnly EnrolledOn, DateOnly? LeftOn);

public sealed class EnrollmentService(EduCoreDbContext db, CentreClock clock, CentreLocks locks, AuditLog audit, LimitService limits)
{
    /// <summary>Held while a seat of the group is given, and while its waiting list changes.</summary>
    internal static string SeatsLock(int groupId) => string.Create(CultureInfo.InvariantCulture, $"seats-{groupId}");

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

    /// <summary>
    /// Enrolls a student, who leaves the group's waiting list if they were on it. One enrolment
    /// into a group at a time, so two people cannot both give away its last seat.
    /// </summary>
    public async Task<Result<EnrollmentView>> EnrollAsync(int groupId, int studentId, DateOnly? enrolledOn, CancellationToken cancellationToken = default)
    {
        try
        {
            return await locks.RunAsync(SeatsLock(groupId), exclusive: true, "groupId",
                ct => EnrollInTurnAsync(groupId, studentId, enrolledOn, ct), cancellationToken);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            return Result<EnrollmentView>.Conflict("studentId", ErrorCodes.AlreadyEnrolled);
        }
    }

    private async Task<Result<EnrollmentView>> EnrollInTurnAsync(int groupId, int studentId, DateOnly? enrolledOn, CancellationToken cancellationToken)
    {
        var group = await db.Groups.AsNoTracking().Where(g => g.Id == groupId)
            .Select(g => new
            {
                g.Name,
                g.IsActive,
                Full = g.Capacity != null && db.Enrollments.Count(e => e.GroupId == g.Id && e.LeftOn == null) >= g.Capacity,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (group is null)
        {
            return Result<EnrollmentView>.NotFound();
        }

        var errors = new ValidationErrors();
        if (!group.IsActive)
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

        if (group.Full)
        {
            return Result<EnrollmentView>.Conflict("groupId", ErrorCodes.GroupFull);
        }

        if (await limits.RefusalAsync(LimitKeys.Enrollments, 1, cancellationToken) is { } refusal)
        {
            return Result<EnrollmentView>.LimitReached(refusal);
        }

        var enrollment = new Enrollment { GroupId = groupId, StudentId = studentId, EnrolledOn = enrolledOn ?? clock.Today };
        db.Enrollments.Add(enrollment);
        var waiting = await db.WaitingEntries.FirstOrDefaultAsync(w => w.GroupId == groupId && w.StudentId == studentId, cancellationToken);
        if (waiting is not null)
        {
            db.WaitingEntries.Remove(waiting);
        }

        // Saved first for the id its audit entry names; both are in the lock's transaction.
        await db.SaveChangesAsync(cancellationToken);
        audit.Record(AuditActions.Enrolled, "enrollment", enrollment.Id, new
        {
            StudentName = student!.FullName,
            Group = group.Name,
            enrollment.EnrolledOn,
            FromWaitingList = waiting is null ? (bool?)null : true,
        });
        await db.SaveChangesAsync(cancellationToken);
        return Result<EnrollmentView>.Ok(new EnrollmentView(
            enrollment.Id, studentId, student.FullName, student.Phone, enrollment.EnrolledOn, null));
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
