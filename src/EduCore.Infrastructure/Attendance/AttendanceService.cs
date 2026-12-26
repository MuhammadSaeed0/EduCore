using EduCore.Infrastructure.Limits;
using EduCore.Domain.Attendance;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Attendance;

public sealed record AttendanceRow(int StudentId, string StudentName, string? StudentPhone, AttendanceStatus? Status);

/// <summary>A group's attendance sheet for one day; <see cref="Exists"/> is false until it is first saved.</summary>
public sealed record SessionView(
    int GroupId,
    string GroupName,
    DateOnly Date,
    bool Exists,
    string? Notes,
    IReadOnlyList<AttendanceRow> Students,
    SessionChangeView? Cancellation,
    SessionChangeView? MakeUp);

public sealed record SessionSummary(int Id, DateOnly Date, int Present, int Absent, int Excused, string? Notes);

public sealed record AttendanceInputRow(int StudentId, AttendanceStatus Status);

public sealed record SessionInput(string? Notes, IReadOnlyList<AttendanceInputRow>? Records);

public sealed record StudentAttendanceItem(int SessionId, int GroupId, string GroupName, DateOnly Date, AttendanceStatus Status);

/// <summary>How a card scan went; anything but <see cref="Present"/> and <see cref="AlreadyPresent"/> recorded nothing.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ScanOutcome>))]
public enum ScanOutcome
{
    Present,
    AlreadyPresent,

    /// <summary>No student or group of this centre has the code's numbers (a typo, or another centre's card).</summary>
    UnknownCard,
    StudentArchived,

    /// <summary>The card is for another group of this centre (named in <see cref="ScanResult.CardGroupName"/>).</summary>
    WrongGroup,

    /// <summary>The student is not in the chosen group today.</summary>
    NotEnrolled,
}

/// <summary>The result of one scan at the door. Student details are absent for <see cref="ScanOutcome.UnknownCard"/>.</summary>
public sealed record ScanResult(ScanOutcome Outcome, int? StudentId, string? StudentName, int PresentCount, string? CardGroupName = null);

/// <summary>
/// Attendance per group and day. Only students who were in the group on that day
/// (<see cref="Membership.OnDay"/>) can be recorded, and only up to today. Nothing is recorded on
/// a cancelled day (see <see cref="SessionChangeService"/>).
/// </summary>
public sealed class AttendanceService(
    EduCoreDbContext db, CentreClock clock, LimitService limits, AuditLog audit, CentreLocks locks, SessionChangeService changes)
{
    public const int MaxListed = 200;

    public async Task<Result<SessionView>> GetSessionAsync(int groupId, DateOnly date, CancellationToken cancellationToken = default)
    {
        var group = await db.Groups.AsNoTracking()
            .Where(g => g.Id == groupId)
            .Select(g => new { g.Name })
            .FirstOrDefaultAsync(cancellationToken);
        if (group is null)
        {
            return Result<SessionView>.NotFound();
        }

        if (date > clock.Today)
        {
            return Result<SessionView>.Invalid("date", ErrorCodes.InFuture);
        }

        var session = await db.GroupSessions.AsNoTracking()
            .Where(s => s.GroupId == groupId && s.Date == date)
            .Select(s => new { s.Notes, Records = s.Records.Select(r => new { r.StudentId, r.Status }).ToList() })
            .FirstOrDefaultAsync(cancellationToken);

        // Members on that day, plus anyone already recorded (e.g. an enrollment changed afterwards).
        var memberIds = await db.Enrollments.Where(e => e.GroupId == groupId).Where(Membership.OnDay(date))
            .Select(e => e.StudentId)
            .ToListAsync(cancellationToken);
        var recorded = session?.Records.ToDictionary(r => r.StudentId, r => r.Status) ?? [];
        var ids = memberIds.Concat(recorded.Keys).Distinct().ToList();

        var students = await db.Students.AsNoTracking()
            .Where(s => ids.Contains(s.Id))
            .OrderBy(s => s.FullName).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.FullName, s.Phone })
            .ToListAsync(cancellationToken);

        var rows = students
            .Select(s => new AttendanceRow(s.Id, s.FullName, s.Phone, recorded.TryGetValue(s.Id, out var status) ? status : null))
            .ToList();
        var (cancellation, makeUp) = await changes.OnDayAsync(groupId, date, cancellationToken);
        return Result<SessionView>.Ok(new SessionView(
            groupId, group.Name, date, session is not null, session?.Notes, rows, cancellation, makeUp));
    }

    /// <summary>Creates or replaces the day's sheet: students left out of <paramref name="input"/> lose their record.</summary>
    public Task<Result<SessionView>> SaveSessionAsync(
        int groupId, DateOnly date, SessionInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        // Someone else may save the same day's sheet at the same moment: start again on top of theirs.
        return RecordAsync(groupId, "date", ct => TrySaveAsync(groupId, date, input, ct), cancellationToken);
    }

    /// <summary>
    /// Records attendance while nobody can cancel the group's session. Two people recording at the
    /// same moment may still collide on the sheet's keys; the later one starts again.
    /// </summary>
    private async Task<Result<T>> RecordAsync<T>(
        int groupId, string field, Func<CancellationToken, Task<Result<T>>> work, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                return await locks.RunAsync(SessionChangeService.LockName(groupId), exclusive: false, field, work, cancellationToken);
            }
            catch (DbUpdateException exception) when (DbErrors.IsRace(exception))
            {
                db.ChangeTracker.Clear();
            }
        }

        return Result<T>.Conflict(field, ErrorCodes.Busy);
    }

    private async Task<Result<SessionView>> TrySaveAsync(
        int groupId, DateOnly date, SessionInput input, CancellationToken cancellationToken)
    {
        var group = await db.Groups.Where(g => g.Id == groupId).Select(g => new { g.Name, g.IsActive }).FirstOrDefaultAsync(cancellationToken);
        if (group is null)
        {
            return Result<SessionView>.NotFound();
        }

        var errors = new ValidationErrors();
        if (date > clock.Today)
        {
            errors.Add("date", ErrorCodes.InFuture);
        }
        else if (await changes.OnDayAsync(groupId, date, cancellationToken) is { Cancellation: not null, MakeUp: null })
        {
            errors.Add("date", ErrorCodes.SessionCancelled);
        }

        var notes = Input.OptionalText(input.Notes, GroupSession.NotesMaxLength, "notes", errors);
        var records = input.Records ?? [];
        if (records.Any(r => !Enum.IsDefined(r.Status)))
        {
            errors.Add("records", ErrorCodes.OutOfRange);
        }

        if (records.Select(r => r.StudentId).Distinct().Count() != records.Count)
        {
            errors.Add("records", ErrorCodes.Duplicated);
        }

        var session = await db.GroupSessions.Include(s => s.Records)
            .FirstOrDefaultAsync(s => s.GroupId == groupId && s.Date == date, cancellationToken);
        if (session is null && !group.IsActive)
        {
            errors.Add("groupId", ErrorCodes.Archived);
        }

        var requested = records.Select(r => r.StudentId).ToList();
        var members = await db.Enrollments.Where(e => e.GroupId == groupId && requested.Contains(e.StudentId))
            .Where(Membership.OnDay(date))
            .Select(e => e.StudentId)
            .Distinct()
            .ToListAsync(cancellationToken);
        if (requested.Except(members).Any())
        {
            errors.Add("records", ErrorCodes.NotEnrolled);
        }

        if (errors.Any)
        {
            return Result<SessionView>.Invalid(errors);
        }

        if (session is null)
        {
            if (await limits.RefusalAsync(LimitKeys.AttendanceSessions, 1, cancellationToken) is { } refusal)
            {
                return Result<SessionView>.LimitReached(refusal);
            }

            session = new GroupSession { GroupId = groupId, Date = date };
            db.GroupSessions.Add(session);
        }

        session.Notes = notes;
        var wanted = records.ToDictionary(r => r.StudentId, r => r.Status);
        foreach (var record in session.Records.ToList())
        {
            if (wanted.Remove(record.StudentId, out var status))
            {
                record.Status = status;
            }
            else
            {
                db.AttendanceRecords.Remove(record);
            }
        }

        foreach (var (studentId, status) in wanted)
        {
            session.Records.Add(new AttendanceRecord { StudentId = studentId, Status = status });
        }

        // Saved with the sheet; a race undoes both and starts again.
        audit.Record(AuditActions.AttendanceSaved, "group", groupId, new
        {
            Group = group.Name,
            Date = date,
            Present = records.Count(r => r.Status == AttendanceStatus.Present),
            Absent = records.Count(r => r.Status == AttendanceStatus.Absent),
            Excused = records.Count(r => r.Status == AttendanceStatus.Excused),
        });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return await GetSessionAsync(groupId, date, cancellationToken);
    }

    /// <summary>
    /// Marks the student whose card was scanned present in the group's session today, creating the
    /// session if needed. Other students' records are left as they are.
    /// </summary>
    public Task<Result<ScanResult>> ScanAsync(int groupId, string? code, CancellationToken cancellationToken = default) =>
        RecordAsync(groupId, "code", ct => TryScanAsync(groupId, code, ct), cancellationToken);

    private async Task<Result<ScanResult>> TryScanAsync(int groupId, string? code, CancellationToken cancellationToken)
    {
        var group = await db.Groups.Where(g => g.Id == groupId).Select(g => new { g.Name, g.IsActive }).FirstOrDefaultAsync(cancellationToken);
        if (group is null)
        {
            return Result<ScanResult>.NotFound();
        }

        var today = clock.Today;
        var session = await db.GroupSessions.Include(s => s.Records)
            .FirstOrDefaultAsync(s => s.GroupId == groupId && s.Date == today, cancellationToken);
        int Present() => session?.Records.Count(r => r.Status == AttendanceStatus.Present) ?? 0;
        if (session is null && !group.IsActive)
        {
            return Result<ScanResult>.Invalid("groupId", ErrorCodes.Archived);
        }

        if (await changes.OnDayAsync(groupId, today, cancellationToken) is { Cancellation: not null, MakeUp: null })
        {
            return Result<ScanResult>.Invalid("groupId", ErrorCodes.SessionCancelled);
        }

        // The query filters keep the search inside this centre: another centre's card is unknown here.
        var read = CardCode.TryRead(code, out var studentNumber, out var groupNumber);
        var student = !read
            ? null
            : await db.Students.AsNoTracking()
                .Where(s => s.Number == studentNumber)
                .Select(s => new { s.Id, s.FullName, s.IsActive })
                .FirstOrDefaultAsync(cancellationToken);
        var cardGroup = student is null
            ? null
            : await db.Groups.AsNoTracking()
                .Where(g => g.Number == groupNumber)
                .Select(g => new { g.Id, g.Name })
                .FirstOrDefaultAsync(cancellationToken);
        if (student is null || cardGroup is null)
        {
            return Result<ScanResult>.Ok(new ScanResult(ScanOutcome.UnknownCard, null, null, Present()));
        }

        ScanResult Outcome(ScanOutcome outcome) => new(outcome, student.Id, student.FullName, Present());
        if (!student.IsActive)
        {
            return Result<ScanResult>.Ok(Outcome(ScanOutcome.StudentArchived));
        }

        if (cardGroup.Id != groupId)
        {
            return Result<ScanResult>.Ok(Outcome(ScanOutcome.WrongGroup) with { CardGroupName = cardGroup.Name });
        }

        var member = await db.Enrollments.Where(e => e.GroupId == groupId && e.StudentId == student.Id)
            .Where(Membership.OnDay(today))
            .AnyAsync(cancellationToken);
        if (!member)
        {
            return Result<ScanResult>.Ok(Outcome(ScanOutcome.NotEnrolled));
        }

        var record = session?.Records.FirstOrDefault(r => r.StudentId == student.Id);
        if (record?.Status == AttendanceStatus.Present)
        {
            return Result<ScanResult>.Ok(Outcome(ScanOutcome.AlreadyPresent));
        }

        if (session is null)
        {
            if (await limits.RefusalAsync(LimitKeys.AttendanceSessions, 1, cancellationToken) is { } refusal)
            {
                return Result<ScanResult>.LimitReached(refusal);
            }

            session = new GroupSession { GroupId = groupId, Date = today };
            db.GroupSessions.Add(session);
        }

        if (record is null)
        {
            session.Records.Add(new AttendanceRecord { StudentId = student.Id, Status = AttendanceStatus.Present });
        }
        else
        {
            // Marked absent or excused earlier, but the card was scanned at the door: they came.
            record.Status = AttendanceStatus.Present;
        }

        audit.Record(AuditActions.AttendanceScanned, "student", student.Id, new { student.FullName, Group = group.Name, Date = today });
        await db.SaveChangesAsync(cancellationToken);
        return Result<ScanResult>.Ok(Outcome(ScanOutcome.Present));
    }

    /// <summary>The group's sessions between two dates (default: the last 90 days), newest first.</summary>
    public async Task<Result<IReadOnlyList<SessionSummary>>> ListSessionsAsync(
        int groupId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default)
    {
        if (!await db.Groups.AnyAsync(g => g.Id == groupId, cancellationToken))
        {
            return Result<IReadOnlyList<SessionSummary>>.NotFound();
        }

        var end = to ?? clock.Today;
        var start = from ?? end.AddDays(-90);
        var sessions = await db.GroupSessions.AsNoTracking()
            .Where(s => s.GroupId == groupId && s.Date >= start && s.Date <= end)
            .OrderByDescending(s => s.Date)
            .Take(MaxListed)
            .Select(s => new SessionSummary(
                s.Id,
                s.Date,
                s.Records.Count(r => r.Status == AttendanceStatus.Present),
                s.Records.Count(r => r.Status == AttendanceStatus.Absent),
                s.Records.Count(r => r.Status == AttendanceStatus.Excused),
                s.Notes))
            .ToListAsync(cancellationToken);
        return Result<IReadOnlyList<SessionSummary>>.Ok(sessions);
    }

    /// <summary>A student's attendance, newest first (at most <see cref="MaxListed"/> rows).</summary>
    public async Task<Result<IReadOnlyList<StudentAttendanceItem>>> ForStudentAsync(
        int studentId, CancellationToken cancellationToken = default)
    {
        if (!await db.Students.AnyAsync(s => s.Id == studentId, cancellationToken))
        {
            return Result<IReadOnlyList<StudentAttendanceItem>>.NotFound();
        }

        var items = await db.AttendanceRecords.AsNoTracking()
            .Where(r => r.StudentId == studentId)
            .OrderByDescending(r => r.Session!.Date).ThenBy(r => r.Session!.Group!.Name)
            .Take(MaxListed)
            .Select(r => new StudentAttendanceItem(r.SessionId, r.Session!.GroupId, r.Session.Group!.Name, r.Session.Date, r.Status))
            .ToListAsync(cancellationToken);
        return Result<IReadOnlyList<StudentAttendanceItem>>.Ok(items);
    }
}
