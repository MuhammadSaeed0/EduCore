using System.Globalization;
using EduCore.Domain.Academics;
using EduCore.Domain.Attendance;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Messaging;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Attendance;

public sealed record SessionChangeView(
    int Id,
    int GroupId,
    string GroupName,
    DateOnly Date,
    SessionChangeKind Kind,
    string? Reason,
    TimeOnly? StartTime,
    TimeOnly? EndTime,
    DateOnly? ReplacesDate,
    string CreatedByName);

public sealed record CancelSessionInput(DateOnly? Date, string? Reason);

/// <param name="AllowClash">Save even though the teacher has another session at that time.</param>
public sealed record MakeUpInput(DateOnly? Date, TimeOnly? StartTime, TimeOnly? EndTime, DateOnly? ReplacesDate, string? Note, bool AllowClash);

/// <summary>Another session of the same teacher that overlaps the asked time.</summary>
public sealed record TeacherClash(int GroupId, string GroupName, TimeOnly StartTime, TimeOnly EndTime, bool MakeUp);

/// <summary>The make-up saved, or, when the teacher is busy then, nothing saved and why.</summary>
public sealed record MakeUpResult(SessionChangeView? Change, IReadOnlyList<TeacherClash> Clashes);

/// <summary>The WhatsApp message for one family (one number). <see cref="Phone"/> is null when none can be reached.</summary>
public sealed record SessionChangeMessage(string? Phone, string? GuardianName, IReadOnlyList<string> Students, string Text);

/// <summary>
/// Cancelled and make-up sessions of the centre's groups. A day has one attendance sheet, so a
/// cancellation covers the group's whole day, and a make-up needs a day the group is otherwise
/// free. Changes to one group, and saving its attendance, take turns (<see cref="LockName"/>).
/// </summary>
public sealed class SessionChangeService(
    EduCoreDbContext db, CentreClock clock, CentreLocks locks, AuditLog audit, ITenantContext tenant, TimeProvider time)
{
    /// <summary>How far back a change can be recorded, and how far ahead planned.</summary>
    public const int DaysBack = 90;
    public const int DaysAhead = 365;
    public const int MaxListed = 1000;

    private static readonly string[] DayNames = ["الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت"];

    /// <summary>Held exclusive to change a group's sessions and shared to save its attendance.</summary>
    public static string LockName(int groupId) => string.Create(CultureInfo.InvariantCulture, $"sessions-{groupId}");

    /// <summary>The changes between two dates (default: everything that can still be changed), by date.</summary>
    public async Task<IReadOnlyList<SessionChangeView>> ListAsync(
        DateOnly? from, DateOnly? to, int? groupId = null, int? teacherId = null, CancellationToken cancellationToken = default)
    {
        var start = from ?? clock.Today.AddDays(-DaysBack);
        var end = to ?? clock.Today.AddDays(DaysAhead);
        return await View(db.SessionChanges.AsNoTracking()
                .Where(c => c.Date >= start && c.Date <= end)
                .Where(c => groupId == null || c.GroupId == groupId)
                .Where(c => teacherId == null || c.Group!.TeacherId == teacherId)
                .OrderBy(c => c.Date).ThenBy(c => c.Kind).ThenBy(c => c.GroupId))
            .Take(MaxListed)
            .ToListAsync(cancellationToken);
    }

    public Task<Result<SessionChangeView>> CancelAsync(
        int groupId, CancelSessionInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);
        return locks.RunAsync(LockName(groupId), exclusive: true, "date", async ct =>
        {
            var group = await GroupAsync(groupId, ct);
            if (group is null)
            {
                return Result<SessionChangeView>.NotFound();
            }

            var errors = new ValidationErrors();
            var reason = Input.RequiredText(input.Reason, SessionChange.ReasonMaxLength, "reason", errors);
            var date = CheckDate(input.Date, group.IsActive, errors);
            if (date is { } asked && !errors.Any && !group.Days.Contains(asked.DayOfWeek))
            {
                errors.Add("date", ErrorCodes.NotScheduled);
            }

            if (errors.Any)
            {
                return Result<SessionChangeView>.Invalid(errors);
            }

            var day = date!.Value;
            if (await db.SessionChanges.AnyAsync(c => c.GroupId == groupId && c.Date == day && c.Kind == SessionChangeKind.Cancelled, ct))
            {
                return Result<SessionChangeView>.Conflict("date", ErrorCodes.Duplicate);
            }

            if (!await FreeOfAttendanceAsync(groupId, day, ct))
            {
                return Result<SessionChangeView>.Conflict("date", ErrorCodes.HasAttendance);
            }

            return Result<SessionChangeView>.Ok(await SaveAsync(
                new SessionChange { GroupId = groupId, Date = day, Kind = SessionChangeKind.Cancelled, Reason = reason },
                group.Name, AuditActions.SessionCancelled, actor, ct));
        }, cancellationToken);
    }

    public Task<Result<MakeUpResult>> MakeUpAsync(
        int groupId, MakeUpInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);
        return locks.RunAsync(LockName(groupId), exclusive: true, "date", async ct =>
        {
            var group = await GroupAsync(groupId, ct);
            if (group is null)
            {
                return Result<MakeUpResult>.NotFound();
            }

            var errors = new ValidationErrors();
            var note = Input.OptionalText(input.Note, SessionChange.ReasonMaxLength, "note", errors);
            var date = CheckDate(input.Date, group.IsActive, errors);
            if (input.StartTime is null)
            {
                errors.Add("startTime", ErrorCodes.Required);
            }

            if (input.EndTime is null)
            {
                errors.Add("endTime", ErrorCodes.Required);
            }
            else if (input.EndTime <= input.StartTime)
            {
                errors.Add("endTime", ErrorCodes.InvalidTimes);
            }

            if (errors.Any)
            {
                return Result<MakeUpResult>.Invalid(errors);
            }

            var (day, start, end) = (date!.Value, input.StartTime!.Value, input.EndTime!.Value);
            var changes = await db.SessionChanges.AsNoTracking()
                .Where(c => c.GroupId == groupId && (c.Date == day || c.Date == input.ReplacesDate || c.ReplacesDate == input.ReplacesDate))
                .Select(c => new { c.Date, c.Kind, c.ReplacesDate })
                .ToListAsync(ct);
            if (changes.Any(c => c.Date == day && c.Kind == SessionChangeKind.MakeUp))
            {
                return Result<MakeUpResult>.Conflict("date", ErrorCodes.Duplicate);
            }

            if (group.Days.Contains(day.DayOfWeek) && !changes.Any(c => c.Date == day && c.Kind == SessionChangeKind.Cancelled))
            {
                return Result<MakeUpResult>.Invalid("date", ErrorCodes.AlreadyMeets);
            }

            if (input.ReplacesDate is { } replaced)
            {
                if (!changes.Any(c => c.Date == replaced && c.Kind == SessionChangeKind.Cancelled))
                {
                    return Result<MakeUpResult>.Invalid("replacesDate", ErrorCodes.NotFound);
                }

                if (changes.Any(c => c.Kind == SessionChangeKind.MakeUp && c.ReplacesDate == replaced))
                {
                    return Result<MakeUpResult>.Conflict("replacesDate", ErrorCodes.Duplicate);
                }
            }

            if (!input.AllowClash && await ClashesAsync(group.TeacherId, groupId, day, start, end, ct) is { Count: > 0 } clashes)
            {
                return Result<MakeUpResult>.Ok(new MakeUpResult(null, clashes));
            }

            var saved = await SaveAsync(
                new SessionChange
                {
                    GroupId = groupId,
                    Date = day,
                    Kind = SessionChangeKind.MakeUp,
                    Reason = note,
                    StartTime = start,
                    EndTime = end,
                    ReplacesDate = input.ReplacesDate,
                },
                group.Name, AuditActions.SessionMakeUpAdded, actor, ct);
            return Result<MakeUpResult>.Ok(new MakeUpResult(saved, []));
        }, cancellationToken);
    }

    /// <summary>
    /// Takes a change back, answering it as it was. A make-up attendance was taken at stays, and so
    /// does the cancellation a make-up on the same day stands on.
    /// </summary>
    public Task<Result<SessionChangeView>> UndoAsync(int groupId, int id, CancellationToken cancellationToken = default) =>
        locks.RunAsync(LockName(groupId), exclusive: true, "id", async ct =>
        {
            var change = await db.SessionChanges.Include(c => c.Group)
                .FirstOrDefaultAsync(c => c.Id == id && c.GroupId == groupId, ct);
            if (change is null)
            {
                return Result<SessionChangeView>.NotFound();
            }

            if (change.Kind == SessionChangeKind.Cancelled)
            {
                if (await db.SessionChanges.AnyAsync(c => c.GroupId == groupId && c.Date == change.Date && c.Kind == SessionChangeKind.MakeUp, ct))
                {
                    return Result<SessionChangeView>.Conflict("id", ErrorCodes.HasMakeUp);
                }
            }
            else if (!await FreeOfAttendanceAsync(groupId, change.Date, ct))
            {
                return Result<SessionChangeView>.Conflict("id", ErrorCodes.HasAttendance);
            }

            var name = change.Group!.Name;
            db.SessionChanges.Remove(change);
            audit.Record(AuditActions.SessionChangeUndone, "group", groupId, Details(change, name));
            await db.SaveChangesAsync(ct);
            return Result<SessionChangeView>.Ok(ViewOf(change, name));
        }, cancellationToken);

    /// <summary>
    /// The message about a change for each family of the group that day, by name. A cancellation and
    /// the make-up standing in for it are told together, whichever of the two is asked about.
    /// </summary>
    public async Task<Result<IReadOnlyList<SessionChangeMessage>>> MessagesAsync(int groupId, int id, CancellationToken cancellationToken = default)
    {
        var change = await View(db.SessionChanges.AsNoTracking().Where(c => c.Id == id && c.GroupId == groupId))
            .FirstOrDefaultAsync(cancellationToken);
        if (change is null)
        {
            return Result<IReadOnlyList<SessionChangeMessage>>.NotFound();
        }

        var isMakeUp = change.Kind == SessionChangeKind.MakeUp;
        var other = !isMakeUp || change.ReplacesDate is not null
            ? await View(db.SessionChanges.AsNoTracking().Where(c => c.GroupId == groupId && (isMakeUp
                    ? c.Kind == SessionChangeKind.Cancelled && c.Date == change.ReplacesDate
                    : c.Kind == SessionChangeKind.MakeUp && c.ReplacesDate == change.Date)))
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var (cancelled, makeUp) = isMakeUp ? (other, change) : (change, other);

        var ids = db.Enrollments.Where(e => e.GroupId == groupId).Where(Membership.OnDay(change.Date)).Select(e => e.StudentId);
        var students = await db.Students.AsNoTracking()
            .Where(s => s.IsActive && ids.Contains(s.Id))
            .OrderBy(s => s.FullName).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.FullName, s.GuardianName, s.GuardianPhone, s.Phone })
            .ToListAsync(cancellationToken);
        var centreId = tenant.CentreId;
        var centre = await db.Centres.AsNoTracking().Where(c => c.Id == centreId)
            .Select(c => new { c.Name, c.Phone })
            .FirstAsync(cancellationToken);

        List<string> body = [];
        if (cancelled is not null)
        {
            body.Add($"تم إلغاء حصة يوم {DayText(cancelled.Date)}.");
            body.Add($"السبب: {cancelled.Reason}");
        }

        if (makeUp is not null)
        {
            body.Add($"{(cancelled is null ? "فيه حصة تعويضية" : "الحصة التعويضية")} يوم {DayText(makeUp.Date)}، من {TimeText(makeUp.StartTime!.Value)} إلى {TimeText(makeUp.EndTime!.Value)}.");
        }

        var signature = string.IsNullOrWhiteSpace(centre.Phone) ? centre.Name : $"{centre.Name} - {centre.Phone}";
        IReadOnlyList<SessionChangeMessage> messages =
        [
            .. students
                .Select(s => new { Student = s, Phone = ReminderService.WhatsAppNumber(s.GuardianPhone) ?? ReminderService.WhatsAppNumber(s.Phone) })
                // One message a number; a student nobody can be reached for is listed alone.
                .GroupBy(x => x.Phone ?? string.Create(CultureInfo.InvariantCulture, $"#{x.Student.Id}"))
                .Select(family =>
                {
                    var names = family.Select(x => x.Student.FullName).ToList();
                    var guardian = family.Select(x => x.Student.GuardianName).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
                    string[] lines =
                    [
                        guardian is null ? "السلام عليكم" : $"السلام عليكم {guardian}",
                        $"بخصوص {string.Join(" و", names)} في مجموعة {change.GroupName}:",
                        .. body,
                        signature,
                    ];
                    return new SessionChangeMessage(family.First().Phone, guardian, names, string.Join('\n', lines));
                }),
        ];
        return Result<IReadOnlyList<SessionChangeMessage>>.Ok(messages);
    }

    /// <summary>The group's cancellation and make-up on a day, either or both null.</summary>
    internal async Task<(SessionChangeView? Cancellation, SessionChangeView? MakeUp)> OnDayAsync(int groupId, DateOnly date, CancellationToken cancellationToken)
    {
        var changes = await View(db.SessionChanges.AsNoTracking().Where(c => c.GroupId == groupId && c.Date == date)).ToListAsync(cancellationToken);
        return (changes.Find(c => c.Kind == SessionChangeKind.Cancelled), changes.Find(c => c.Kind == SessionChangeKind.MakeUp));
    }

    private sealed record GroupInfo(string Name, bool IsActive, int TeacherId, IReadOnlyList<DayOfWeek> Days);

    private Task<GroupInfo?> GroupAsync(int groupId, CancellationToken cancellationToken) =>
        db.Groups.AsNoTracking().Where(g => g.Id == groupId)
            .Select(g => new GroupInfo(g.Name, g.IsActive, g.TeacherId, g.Schedules.Select(s => s.Day).ToList()))
            .FirstOrDefaultAsync(cancellationToken);

    private DateOnly? CheckDate(DateOnly? date, bool groupIsActive, ValidationErrors errors)
    {
        if (!groupIsActive)
        {
            errors.Add("groupId", ErrorCodes.Archived);
        }

        if (date is null)
        {
            errors.Add("date", ErrorCodes.Required);
        }
        else if (date < clock.Today.AddDays(-DaysBack) || date > clock.Today.AddDays(DaysAhead))
        {
            errors.Add("date", ErrorCodes.OutOfRange);
        }

        return date;
    }

    /// <summary>
    /// False when a student is on the day's sheet. A sheet with nobody on it is dropped (saved with
    /// the change), or it would still count as a session the teacher held.
    /// </summary>
    private async Task<bool> FreeOfAttendanceAsync(int groupId, DateOnly date, CancellationToken cancellationToken)
    {
        var session = await db.GroupSessions.FirstOrDefaultAsync(s => s.GroupId == groupId && s.Date == date, cancellationToken);
        if (session is null)
        {
            return true;
        }

        if (await db.AttendanceRecords.AnyAsync(r => r.SessionId == session.Id, cancellationToken))
        {
            return false;
        }

        db.GroupSessions.Remove(session);
        return true;
    }

    /// <summary>The teacher's other sessions that day overlapping the time; touching ends do not count.</summary>
    private async Task<IReadOnlyList<TeacherClash>> ClashesAsync(
        int teacherId, int groupId, DateOnly date, TimeOnly start, TimeOnly end, CancellationToken cancellationToken)
    {
        var day = date.DayOfWeek;
        var weekly = await db.GroupSchedules.AsNoTracking()
            .Where(s => s.Day == day && s.GroupId != groupId && s.StartTime < end && s.EndTime > start)
            .Join(db.Groups.Where(g => g.TeacherId == teacherId && g.IsActive), s => s.GroupId, g => g.Id,
                (s, g) => new { g.Id, g.Name, s.StartTime, s.EndTime })
            .Where(x => !db.SessionChanges.Any(c => c.GroupId == x.Id && c.Date == date && c.Kind == SessionChangeKind.Cancelled))
            .ToListAsync(cancellationToken);
        var makeUps = await db.SessionChanges.AsNoTracking()
            .Where(c => c.Kind == SessionChangeKind.MakeUp && c.Date == date && c.GroupId != groupId
                && c.StartTime < end && c.EndTime > start
                && c.Group!.TeacherId == teacherId && c.Group.IsActive)
            .Select(c => new { c.GroupId, c.Group!.Name, c.StartTime, c.EndTime })
            .ToListAsync(cancellationToken);
        return
        [
            .. weekly.Select(x => new TeacherClash(x.Id, x.Name, x.StartTime, x.EndTime, false))
                .Concat(makeUps.Select(x => new TeacherClash(x.GroupId, x.Name, x.StartTime!.Value, x.EndTime!.Value, true)))
                .OrderBy(c => c.StartTime).ThenBy(c => c.GroupName, StringComparer.Ordinal),
        ];
    }

    private async Task<SessionChangeView> SaveAsync(SessionChange change, string groupName, string action, Actor actor, CancellationToken cancellationToken)
    {
        change.CreatedAtUtc = time.GetUtcNow().UtcDateTime;
        change.CreatedByName = actor.Name.Length <= SessionChange.UserNameMaxLength ? actor.Name : actor.Name[..SessionChange.UserNameMaxLength];
        db.SessionChanges.Add(change);
        audit.Record(action, "group", change.GroupId, Details(change, groupName));
        await db.SaveChangesAsync(cancellationToken);
        return ViewOf(change, groupName);
    }

    private static object Details(SessionChange change, string groupName) => new
    {
        Group = groupName,
        change.Date,
        MakeUp = change.Kind == SessionChangeKind.MakeUp,
        change.StartTime,
        change.EndTime,
        change.ReplacesDate,
        change.Reason,
    };

    private static SessionChangeView ViewOf(SessionChange c, string groupName) =>
        new(c.Id, c.GroupId, groupName, c.Date, c.Kind, c.Reason, c.StartTime, c.EndTime, c.ReplacesDate, c.CreatedByName);

    private static IQueryable<SessionChangeView> View(IQueryable<SessionChange> changes) =>
        changes.Select(c => new SessionChangeView(
            c.Id, c.GroupId, c.Group!.Name, c.Date, c.Kind, c.Reason, c.StartTime, c.EndTime, c.ReplacesDate, c.CreatedByName));

    private static string DayText(DateOnly date) =>
        $"{DayNames[(int)date.DayOfWeek]} {date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";

    private static string TimeText(TimeOnly value) =>
        string.Create(CultureInfo.InvariantCulture, $"{(value.Hour % 12 == 0 ? 12 : value.Hour % 12)}:{value.Minute:00} {(value.Hour < 12 ? "ص" : "م")}");
}
