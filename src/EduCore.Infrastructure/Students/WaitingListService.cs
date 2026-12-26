using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Messaging;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Students;

/// <param name="Phone">The WhatsApp number of the guardian (or the student); null when neither has one.</param>
/// <param name="Text">The message telling the family that a seat has opened.</param>
public sealed record WaitingEntryView(
    int Id, int StudentId, string StudentName, string? Note, DateTime CreatedAtUtc, string CreatedByName, string? Phone, string Text);

/// <summary>
/// Students waiting for a seat in a full group, first come first in line. Joining and leaving the
/// list take turns with enrolling into the same group (<see cref="EnrollmentService.SeatsLock"/>).
/// </summary>
public sealed class WaitingListService(
    EduCoreDbContext db, CentreLocks locks, AuditLog audit, ITenantContext tenant, TimeProvider time)
{
    public async Task<Result<IReadOnlyList<WaitingEntryView>>> ListAsync(int groupId, CancellationToken cancellationToken = default) =>
        await db.Groups.AnyAsync(g => g.Id == groupId, cancellationToken)
            ? Result<IReadOnlyList<WaitingEntryView>>.Ok(await ViewAsync(db.WaitingEntries.Where(w => w.GroupId == groupId), cancellationToken))
            : Result<IReadOnlyList<WaitingEntryView>>.NotFound();

    public Task<Result<WaitingEntryView>> AddAsync(
        int groupId, int studentId, string? note, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        return locks.RunAsync(EnrollmentService.SeatsLock(groupId), exclusive: true, "groupId", async ct =>
        {
            var group = await db.Groups.AsNoTracking().Where(g => g.Id == groupId)
                .Select(g => new
                {
                    g.Name,
                    g.IsActive,
                    Full = g.Capacity != null && db.Enrollments.Count(e => e.GroupId == g.Id && e.LeftOn == null) >= g.Capacity,
                })
                .FirstOrDefaultAsync(ct);
            if (group is null)
            {
                return Result<WaitingEntryView>.NotFound();
            }

            var errors = new ValidationErrors();
            if (!group.IsActive)
            {
                errors.Add("groupId", ErrorCodes.Archived);
            }

            var text = Input.OptionalText(note, WaitingEntry.NoteMaxLength, "note", errors);
            var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId)
                .Select(s => new { s.FullName, s.IsActive })
                .FirstOrDefaultAsync(ct);
            if (student is not { IsActive: true })
            {
                errors.Add("studentId", student is null ? ErrorCodes.NotFound : ErrorCodes.Archived);
            }

            if (errors.Any)
            {
                return Result<WaitingEntryView>.Invalid(errors);
            }

            if (await db.Enrollments.AnyAsync(e => e.GroupId == groupId && e.StudentId == studentId && e.LeftOn == null, ct))
            {
                return Result<WaitingEntryView>.Conflict("studentId", ErrorCodes.AlreadyEnrolled);
            }

            var waiting = await db.WaitingEntries.Where(w => w.GroupId == groupId).Select(w => w.StudentId).ToListAsync(ct);
            if (waiting.Contains(studentId))
            {
                return Result<WaitingEntryView>.Conflict("studentId", ErrorCodes.Duplicate);
            }

            // With a seat free the student is simply enrolled, unless others were waiting for it first.
            if (!group.Full && waiting.Count == 0)
            {
                return Result<WaitingEntryView>.Conflict("groupId", ErrorCodes.HasSeats);
            }

            var entry = new WaitingEntry
            {
                GroupId = groupId,
                StudentId = studentId,
                Note = text,
                CreatedAtUtc = time.GetUtcNow().UtcDateTime,
                CreatedByName = actor.Name.Length <= WaitingEntry.UserNameMaxLength ? actor.Name : actor.Name[..WaitingEntry.UserNameMaxLength],
            };
            db.WaitingEntries.Add(entry);
            audit.Record(AuditActions.WaitingAdded, "group", groupId, new { StudentName = student!.FullName, Group = group.Name, Note = text });
            await db.SaveChangesAsync(ct);
            return Result<WaitingEntryView>.Ok((await ViewAsync(db.WaitingEntries.Where(w => w.Id == entry.Id), ct))[0]);
        }, cancellationToken);
    }

    /// <summary>Takes a student off the list; the result is the entry removed.</summary>
    public Task<Result<WaitingEntryView>> RemoveAsync(int groupId, int id, CancellationToken cancellationToken = default) =>
        locks.RunAsync(EnrollmentService.SeatsLock(groupId), exclusive: true, "groupId", async ct =>
        {
            var entries = db.WaitingEntries.Where(w => w.Id == id && w.GroupId == groupId);
            var entry = await entries.Include(w => w.Group).FirstOrDefaultAsync(ct);
            if (entry is null)
            {
                return Result<WaitingEntryView>.NotFound();
            }

            var view = (await ViewAsync(entries, ct))[0];
            db.WaitingEntries.Remove(entry);
            audit.Record(AuditActions.WaitingRemoved, "group", groupId, new { view.StudentName, Group = entry.Group!.Name, entry.Note });
            await db.SaveChangesAsync(ct);
            return Result<WaitingEntryView>.Ok(view);
        }, cancellationToken);

    private async Task<IReadOnlyList<WaitingEntryView>> ViewAsync(IQueryable<WaitingEntry> entries, CancellationToken cancellationToken)
    {
        var rows = await entries.AsNoTracking().OrderBy(w => w.Id)
            .Select(w => new
            {
                w.Id,
                w.StudentId,
                Student = w.Student!.FullName,
                w.Student.Phone,
                w.Student.GuardianName,
                w.Student.GuardianPhone,
                Group = w.Group!.Name,
                w.Note,
                w.CreatedAtUtc,
                w.CreatedByName,
            })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var centreId = tenant.CentreId;
        var centre = await db.Centres.AsNoTracking().Where(c => c.Id == centreId)
            .Select(c => new { c.Name, c.Phone })
            .FirstAsync(cancellationToken);
        var signature = string.IsNullOrWhiteSpace(centre.Phone) ? centre.Name : $"{centre.Name} - {centre.Phone}";
        return
        [
            .. rows.Select(w =>
            {
                string[] lines =
                [
                    string.IsNullOrWhiteSpace(w.GuardianName) ? "السلام عليكم" : $"السلام عليكم {w.GuardianName}",
                    $"بخصوص {w.Student}:",
                    $"فيه مكان متاح دلوقتي في مجموعة {w.Group}.",
                    "برجاء الرد لتأكيد التسجيل.",
                    signature,
                ];
                return new WaitingEntryView(
                    w.Id, w.StudentId, w.Student, w.Note, DateTime.SpecifyKind(w.CreatedAtUtc, DateTimeKind.Utc), w.CreatedByName,
                    ReminderService.WhatsAppNumber(w.GuardianPhone) ?? ReminderService.WhatsAppNumber(w.Phone),
                    string.Join('\n', lines));
            }),
        ];
    }
}
