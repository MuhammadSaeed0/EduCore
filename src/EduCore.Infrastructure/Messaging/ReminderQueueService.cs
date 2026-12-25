using EduCore.Domain.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Messaging;

/// <param name="RemainingPiasters">What the student owes up to the month.</param>
/// <param name="Reminded">
/// A reminder opened in the month for this number named the student. The button on a student's page
/// names only that student, so a sibling who owes is still to be reminded.
/// </param>
public sealed record ReminderStudent(int Id, string FullName, bool IsActive, int RemainingPiasters, bool Reminded);

/// <param name="AmountPiasters">What the message asked for, which may differ from what is owed now.</param>
/// <param name="UndoSeconds">How long the signed-in person can still undo it; 0 when they cannot.</param>
public sealed record LastReminder(int Id, DateTime CreatedAtUtc, string ByName, int AmountPiasters, int UndoSeconds);

/// <summary>A guardian who owes money, siblings together.</summary>
/// <param name="WhatsAppNumber">Where the message goes (201…), or null when no number on file is a mobile.</param>
/// <param name="Phone">The same number as it is on file, or the number to call instead; null when there is none.</param>
/// <param name="Last">The month's latest reminder to this number, or null when there was none.</param>
public sealed record ReminderRow(
    string? WhatsAppNumber, string? Phone, string? GuardianName, IReadOnlyList<ReminderStudent> Students, int RemainingPiasters, LastReminder? Last);

public sealed record ReminderList(DateOnly Month, IReadOnlyList<ReminderRow> Rows);

/// <param name="StudentId">Any student of the family.</param>
/// <param name="SeenReminderId">The latest reminder the page showed for the family, or null when it showed none.</param>
public sealed record OpenReminderInput(int StudentId, int? SeenReminderId);

/// <param name="Phone">The WhatsApp number in international form, digits only.</param>
/// <param name="Row">The family's row as it is now.</param>
public sealed record OpenedReminder(string Phone, string Text, ReminderRow Row);

/// <summary>
/// The month's reminders, one guardian after the other: who owes money up to the month, and who was
/// already reminded in it. A family is everyone reached by the same WhatsApp number, so siblings get
/// one message with the total. Students who left are included, as on the overdue page.
/// </summary>
public sealed class ReminderQueueService(EduCoreDbContext db, CentreClock clock, CentreLocks locks, ReminderService reminders)
{
    /// <summary>How long the page offers the undo.</summary>
    private static readonly TimeSpan UndoWindow = TimeSpan.FromMinutes(1);

    /// <summary>An undo pressed in the last second still counts, however slow the connection.</summary>
    private static readonly TimeSpan UndoGrace = TimeSpan.FromSeconds(10);

    /// <summary>Everyone who owes money up to the month, largest amount first.</summary>
    public async Task<Result<ReminderList>> ListAsync(DateOnly month, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsDue(month))
        {
            return Result<ReminderList>.Invalid("month", ErrorCodes.OutOfRange);
        }

        var families = await FamiliesAsync(month, cancellationToken);
        var opened = (await db.GuardianReminders.AsNoTracking().Include(r => r.Students).Where(r => r.Month == month).ToListAsync(cancellationToken))
            .ToLookup(r => r.Phone, StringComparer.Ordinal);
        var rows = families
            .Select(f => f.Row(f.Contact.WhatsAppNumber is { } number ? [.. opened[number]] : [], actor))
            .OrderByDescending(r => r.RemainingPiasters)
            .ThenBy(r => r.Students[0].FullName, StringComparer.Ordinal)
            .ThenBy(r => r.Students[0].Id)
            .ToList();
        return Result<ReminderList>.Ok(new ReminderList(month, rows));
    }

    /// <summary>
    /// The message for a student's family, with what it owes at this moment, recorded as opened. It is
    /// refused when the family was reminded after the page was read, so two people going through the
    /// same list do not remind it twice.
    /// </summary>
    public async Task<Result<OpenedReminder>> OpenAsync(DateOnly month, OpenReminderInput input, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(actor);
        if (!IsDue(month))
        {
            return Result<OpenedReminder>.Invalid("month", ErrorCodes.OutOfRange);
        }

        return await locks.RunAsync(
            CentreLocks.Reminders, exclusive: true, "reminder", ct => OpenLockedAsync(month, input, actor, ct), cancellationToken);
    }

    private async Task<Result<OpenedReminder>> OpenLockedAsync(DateOnly month, OpenReminderInput input, Actor actor, CancellationToken cancellationToken)
    {
        var student = await db.Students.AsNoTracking().Where(s => s.Id == input.StudentId)
            .Select(s => new { s.Id, s.Phone, s.GuardianPhone })
            .FirstOrDefaultAsync(cancellationToken);
        if (student is null)
        {
            return Result<OpenedReminder>.NotFound();
        }

        // The student asked for may have paid meanwhile while a sibling still owes.
        var contact = Contact.Of(student.Id, student.Phone, student.GuardianPhone);
        var family = (await FamiliesAsync(month, cancellationToken)).SingleOrDefault(f => f.Contact.Key == contact.Key);
        if (family is null)
        {
            return Result<OpenedReminder>.Conflict("student", ErrorCodes.NothingOwed);
        }

        if (contact.WhatsAppNumber is not { } number)
        {
            return Result<OpenedReminder>.Conflict("phone", ErrorCodes.NoMobile);
        }

        var latest = await db.GuardianReminders.Where(r => r.Month == month && r.Phone == number).MaxAsync(r => (int?)r.Id, cancellationToken);
        if (latest > (input.SeenReminderId ?? 0))
        {
            return Result<OpenedReminder>.Conflict("reminder", ErrorCodes.AlreadyReminded);
        }

        var text = await reminders.PaymentTextAsync(
            [.. family.Students.Select(s => s.FullName)], family.GuardianName, family.RemainingPiasters, family.Months, cancellationToken);
        var entry = ReminderService.LogEntry(month, number, family.RemainingPiasters, family.Students.Select(s => s.Id), actor);
        db.GuardianReminders.Add(entry);
        await db.SaveChangesAsync(cancellationToken);
        return Result<OpenedReminder>.Ok(new OpenedReminder(number, text, family.Row([entry], actor)));
    }

    /// <summary>Takes back a reminder opened by mistake: within a minute, by the person who opened it.</summary>
    public async Task<Result<bool>> UndoAsync(int id, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var entry = await db.GuardianReminders.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (entry is null)
        {
            return Result<bool>.NotFound();
        }

        if (entry.RecordedByUserId != actor.UserId || DateTime.UtcNow - entry.CreatedAtUtc > UndoWindow + UndoGrace)
        {
            return Result<bool>.Conflict("reminder", ErrorCodes.UndoClosed);
        }

        db.GuardianReminders.Remove(entry);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Pressed twice: the first one removed it.
            db.ChangeTracker.Clear();
            return Result<bool>.NotFound();
        }

        return Result<bool>.Ok(true);
    }

    /// <summary>Charges made early for later months are not due yet, so the list ends at this month.</summary>
    private bool IsDue(DateOnly month) =>
        Months.IsMonthStart(month) && month >= Months.Earliest && month <= Months.Start(clock.Today);

    private async Task<List<Family>> FamiliesAsync(DateOnly month, CancellationToken cancellationToken)
    {
        var owed = await db.MonthlyCharges.AsNoTracking()
            .Where(c => c.Month <= month && c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters > 0)
            .GroupBy(c => new { c.StudentId, c.Month })
            .Select(g => new { g.Key.StudentId, g.Key.Month, Remaining = g.Sum(c => c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters) })
            .Join(db.Students, o => o.StudentId, s => s.Id, (o, s) => new
            {
                s.Id, s.FullName, s.GuardianName, s.Phone, s.GuardianPhone, s.IsActive, o.Month, o.Remaining,
            })
            .ToListAsync(cancellationToken);

        return owed
            .GroupBy(o => Contact.Of(o.Id, o.Phone, o.GuardianPhone).Key, StringComparer.Ordinal)
            .Select(g =>
            {
                var students = g.GroupBy(o => o.Id)
                    .Select(s => (Info: s.First(), Remaining: s.Sum(o => o.Remaining)))
                    .OrderBy(s => s.Info.FullName, StringComparer.Ordinal).ThenBy(s => s.Info.Id)
                    .ToList();
                var first = students[0].Info;
                return new Family(
                    Contact.Of(first.Id, first.Phone, first.GuardianPhone),
                    students.Select(s => s.Info.GuardianName).FirstOrDefault(name => !string.IsNullOrWhiteSpace(name)),
                    [.. students.Select(s => new ReminderStudent(s.Info.Id, s.Info.FullName, s.Info.IsActive, s.Remaining, Reminded: false))],
                    [.. g.Select(o => o.Month).Distinct().Order()]);
            })
            .ToList();
    }

    /// <summary>How a student's guardian is reached; students with the same key are one family.</summary>
    private sealed record Contact(string Key, string? WhatsAppNumber, string? Phone)
    {
        public static Contact Of(int studentId, string? phone, string? guardianPhone)
        {
            foreach (var stored in new[] { guardianPhone, phone })
            {
                if (ReminderService.WhatsAppNumber(stored) is { } number)
                {
                    return new Contact($"whatsapp/{number}", number, stored);
                }
            }

            return string.IsNullOrEmpty(guardianPhone)
                ? new Contact($"student/{studentId}", null, string.IsNullOrEmpty(phone) ? null : phone)
                : new Contact($"phone/{guardianPhone}", null, guardianPhone);
        }
    }

    private sealed record Family(Contact Contact, string? GuardianName, IReadOnlyList<ReminderStudent> Students, IReadOnlyList<DateOnly> Months)
    {
        public int RemainingPiasters { get; } = Students.Sum(s => s.RemainingPiasters);

        /// <param name="opened">The month's reminders to the family's number.</param>
        public ReminderRow Row(IReadOnlyList<GuardianReminder> opened, Actor actor)
        {
            var last = opened.MaxBy(r => r.Id);
            var named = opened.SelectMany(r => r.Students).Select(s => s.StudentId).ToHashSet();
            return new ReminderRow(
                Contact.WhatsAppNumber, Contact.Phone, GuardianName,
                [.. Students.Select(s => s with { Reminded = named.Contains(s.Id) })],
                RemainingPiasters,
                last is null ? null : new LastReminder(last.Id, last.CreatedAtUtc, last.RecordedByName, last.AmountPiasters, UndoSeconds(last, actor)));
        }

        private static int UndoSeconds(GuardianReminder last, Actor actor)
        {
            if (last.RecordedByUserId != actor.UserId)
            {
                return 0;
            }

            var left = UndoWindow - (DateTime.UtcNow - last.CreatedAtUtc);
            return (int)Math.Ceiling(Math.Clamp(left.TotalSeconds, 0, UndoWindow.TotalSeconds));
        }
    }
}
