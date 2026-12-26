using EduCore.Infrastructure.Limits;
using EduCore.Domain.Academics;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Academics;

public sealed record ScheduleInput(DayOfWeek Day, TimeOnly StartTime, TimeOnly EndTime);

public sealed record GroupInput(
    string? Name,
    int SubjectId,
    int GradeId,
    int TeacherId,
    int MonthlyFeePiasters,
    IReadOnlyList<ScheduleInput>? Schedules,
    int? Capacity = null);

public sealed record ScheduleView(DayOfWeek Day, TimeOnly StartTime, TimeOnly EndTime);

public sealed record GroupView(
    int Id,
    string Name,
    int SubjectId,
    string SubjectName,
    int GradeId,
    string GradeName,
    int TeacherId,
    string TeacherName,
    int MonthlyFeePiasters,
    bool IsActive,
    int ActiveStudents,
    IReadOnlyList<ScheduleView> Schedules,
    int? Capacity,
    int Waiting);

public sealed record GroupFilter(int? SubjectId = null, int? GradeId = null, int? TeacherId = null, bool IncludeArchived = false);

public sealed class GroupService(EduCoreDbContext db, AuditLog audit, LimitService limits)
{
    public async Task<IReadOnlyList<GroupView>> ListAsync(GroupFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var query = db.Groups.AsNoTracking().Where(g => filter.IncludeArchived || g.IsActive);
        if (filter.SubjectId is { } subjectId)
        {
            query = query.Where(g => g.SubjectId == subjectId);
        }

        if (filter.GradeId is { } gradeId)
        {
            query = query.Where(g => g.GradeId == gradeId);
        }

        if (filter.TeacherId is { } teacherId)
        {
            query = query.Where(g => g.TeacherId == teacherId);
        }

        return await Project(query.OrderBy(g => g.Name)).ToListAsync(cancellationToken);
    }

    public async Task<Result<GroupView>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var group = await Project(db.Groups.AsNoTracking().Where(g => g.Id == id)).FirstOrDefaultAsync(cancellationToken);
        return group is null ? Result<GroupView>.NotFound() : Result<GroupView>.Ok(group);
    }

    public async Task<Result<GroupView>> SaveAsync(int? id, GroupInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        Group? group = null;
        if (id is not null)
        {
            group = await db.Groups.Include(g => g.Schedules).FirstOrDefaultAsync(g => g.Id == id, cancellationToken);
            if (group is null)
            {
                return Result<GroupView>.NotFound();
            }
        }

        var errors = new ValidationErrors();
        var name = Input.RequiredText(input.Name, Group.NameMaxLength, "name", errors);
        if (input.MonthlyFeePiasters is < 0 or > Group.MaxMonthlyFeePiasters)
        {
            errors.Add("monthlyFee", ErrorCodes.OutOfRange);
        }

        if (input.Capacity is < 1 or > Group.MaxCapacity)
        {
            errors.Add("capacity", ErrorCodes.OutOfRange);
        }

        var schedules = input.Schedules ?? [];
        if (schedules.Count > Group.MaxSchedules)
        {
            errors.Add("schedules", ErrorCodes.TooMany);
        }

        if (schedules.Any(s => !Enum.IsDefined(s.Day) || s.EndTime <= s.StartTime))
        {
            errors.Add("schedules", ErrorCodes.InvalidTimes);
        }

        // Every referenced row is looked up through the centre filter: an id of another centre
        // is indistinguishable from one that does not exist. A reference may stay on an archived
        // row it already had, but a new reference must be active.
        await CheckReferenceAsync(db.Subjects.Where(s => s.Id == input.SubjectId).Select(s => (bool?)s.IsActive),
            "subjectId", group?.SubjectId == input.SubjectId, errors, cancellationToken);
        await CheckReferenceAsync(db.Grades.Where(g => g.Id == input.GradeId).Select(g => (bool?)g.IsActive),
            "gradeId", group?.GradeId == input.GradeId, errors, cancellationToken);
        await CheckReferenceAsync(db.Teachers.Where(t => t.Id == input.TeacherId).Select(t => (bool?)t.IsActive),
            "teacherId", group?.TeacherId == input.TeacherId, errors, cancellationToken);

        if (errors.Any)
        {
            return Result<GroupView>.Invalid(errors);
        }

        if (group is null)
        {
            if (await limits.RefusalAsync(LimitKeys.Groups, 1, cancellationToken) is { } refusal)
            {
                return Result<GroupView>.LimitReached(refusal);
            }

            var names = await db.Teachers.Where(t => t.Id == input.TeacherId)
                .Select(t => new
                {
                    Teacher = t.FullName,
                    Subject = db.Subjects.Where(s => s.Id == input.SubjectId).Select(s => s.Name).First(),
                    Grade = db.Grades.Where(g => g.Id == input.GradeId).Select(g => g.Name).First(),
                })
                .FirstAsync(cancellationToken);
            var created = await audit.AddAsync(
                () => new Group
                {
                    Name = name,
                    SubjectId = input.SubjectId,
                    GradeId = input.GradeId,
                    TeacherId = input.TeacherId,
                    MonthlyFeePiasters = input.MonthlyFeePiasters,
                    Capacity = input.Capacity,
                    Schedules = SchedulesOf(schedules),
                },
                AuditActions.GroupCreated, "group", g => g.Id,
                g => new { g.Name, names.Teacher, names.Subject, names.Grade, g.MonthlyFeePiasters, g.Capacity },
                cancellationToken);
            db.ChangeTracker.Clear();
            return await GetAsync(created.Id, cancellationToken);
        }

        group.Name = name;
        group.SubjectId = input.SubjectId;
        group.GradeId = input.GradeId;
        group.TeacherId = input.TeacherId;
        group.MonthlyFeePiasters = input.MonthlyFeePiasters;
        group.Capacity = input.Capacity;

        // The schedule is replaced as a whole.
        db.GroupSchedules.RemoveRange(group.Schedules);
        group.Schedules = SchedulesOf(schedules);

        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(group.Id, cancellationToken);
    }

    private static List<GroupSchedule> SchedulesOf(IEnumerable<ScheduleInput> schedules) =>
        schedules
            .OrderBy(s => s.Day).ThenBy(s => s.StartTime)
            .Select(s => new GroupSchedule { Day = s.Day, StartTime = s.StartTime, EndTime = s.EndTime })
            .ToList();

    public async Task<Result<GroupView>> SetActiveAsync(int id, bool active, CancellationToken cancellationToken = default)
    {
        var group = await db.Groups.FirstOrDefaultAsync(g => g.Id == id, cancellationToken);
        if (group is null)
        {
            return Result<GroupView>.NotFound();
        }

        if (group.IsActive != active)
        {
            audit.Record(active ? AuditActions.GroupRestored : AuditActions.GroupArchived, "group", group.Id, new { group.Name });
        }

        group.IsActive = active;
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    private static async Task CheckReferenceAsync(
        IQueryable<bool?> isActive, string field, bool unchanged, ValidationErrors errors, CancellationToken cancellationToken)
    {
        var active = await isActive.FirstOrDefaultAsync(cancellationToken);
        if (active is null)
        {
            errors.Add(field, ErrorCodes.NotFound);
        }
        else if (active == false && !unchanged)
        {
            errors.Add(field, ErrorCodes.Archived);
        }
    }

    private IQueryable<GroupView> Project(IQueryable<Group> groups) =>
        groups.Select(g => new GroupView(
            g.Id,
            g.Name,
            g.SubjectId,
            g.Subject!.Name,
            g.GradeId,
            g.Grade!.Name,
            g.TeacherId,
            g.Teacher!.FullName,
            g.MonthlyFeePiasters,
            g.IsActive,
            db.Enrollments.Count(e => e.GroupId == g.Id && e.LeftOn == null),
            g.Schedules
                .OrderBy(s => s.Day).ThenBy(s => s.StartTime)
                .Select(s => new ScheduleView(s.Day, s.StartTime, s.EndTime))
                .ToList(),
            g.Capacity,
            db.WaitingEntries.Count(w => w.GroupId == g.Id)));
}
