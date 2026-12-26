using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using EduCore.Domain.Billing;
using EduCore.Domain.Centres;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Messaging;

/// <param name="Template">The wording in use: the centre's own, or the default.</param>
/// <param name="IsDefault">The centre has not written its own wording.</param>
/// <param name="Reviewed">A manager has saved the wording at least once, the default included.</param>
public sealed record ReminderTemplateView(
    string Template, bool IsDefault, string DefaultTemplate, IReadOnlyList<string> Placeholders, bool Reviewed);

public sealed record ReminderTemplateInput(string? Template);

/// <param name="Phone">The WhatsApp number in international form, digits only (e.g. 201001234567).</param>
/// <param name="Text">The reminder, ready to send.</param>
public sealed record PaymentReminder(string Phone, string Text, int RemainingPiasters);

/// <param name="Absent">Unexcused absences in the month, in the groups the student is still in.</param>
public sealed record AbsenceReminder(string Phone, string Text, int Absent);

/// <summary>
/// WhatsApp payment reminders to guardians. No message is sent from here: the reminder is
/// built on the server from the centre's own figures, and the staff member sends it from
/// WhatsApp themselves. Each reminder prepared is recorded in the audit trail, and a payment
/// reminder also counts in the month's list (<see cref="ReminderQueueService"/>).
/// </summary>
public sealed partial class ReminderService(
    EduCoreDbContext db, ITenantContext tenant, CentreClock clock, AuditLog audit, AbsenceReportService absences)
{
    public const string StudentName = "{اسم_الطالب}";
    public const string GuardianName = "{ولي_الأمر}";
    public const string Amount = "{المبلغ}";
    public const string MonthsOwed = "{الشهور}";
    public const string CentreName = "{اسم_السنتر}";
    public const string CentrePhone = "{تليفون_السنتر}";

    /// <summary>More months than this are written as a range ("from … to …").</summary>
    private const int MonthsListedOneByOne = 3;

    public static IReadOnlyList<string> Placeholders { get; } = [StudentName, GuardianName, Amount, MonthsOwed, CentreName, CentrePhone];

    public static readonly string DefaultTemplate =
        $"السلام عليكم {GuardianName}\n" +
        $"نحب نفكّر حضرتك إن على {StudentName} مبلغ {Amount} عن {MonthsOwed}.\n" +
        "برجاء السداد في أقرب وقت، ولو حضرتك دفعت تجاهل الرسالة دي.\n" +
        $"{CentreName} - {CentrePhone}";

    /// <summary>Absence reminders have one fixed wording, filled from the month's attendance.</summary>
    public static readonly string AbsenceTemplate =
        "السلام عليكم {ولي_الأمر}\n" +
        "نحب نبلغ حضرتك إن {اسم_الطالب} غاب {عدد_الحصص} بدون عذر في {الشهر}: {المجموعات}.\n" +
        "لو في سبب للغياب برجاء التواصل معانا.\n" +
        $"{CentreName} - {CentrePhone}";

    private static readonly string[] MonthNames =
        ["يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو", "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"];

    public async Task<ReminderTemplateView> GetTemplateAsync(CancellationToken cancellationToken = default)
    {
        var centreId = tenant.CentreId;
        var row = await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new { c.ReminderTemplate, c.ReminderTemplateReviewedAtUtc })
            .FirstOrDefaultAsync(cancellationToken);
        return View(row?.ReminderTemplate, IsReviewed(row?.ReminderTemplate, row?.ReminderTemplateReviewedAtUtc));
    }

    /// <summary>
    /// Saves the centre's wording; blank, or the default itself, goes back to the default. Saving,
    /// even unchanged, marks the wording as reviewed for the setup checklist.
    /// </summary>
    public async Task<Result<ReminderTemplateView>> SetTemplateAsync(ReminderTemplateInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var text = Normalize(input.Template);
        if (text.Length > Centre.ReminderTemplateMaxLength)
        {
            return Result<ReminderTemplateView>.Invalid("template", ErrorCodes.TooLong);
        }

        var own = text.Length == 0 || text == DefaultTemplate ? null : text;
        var centreId = tenant.CentreId;
        var centre = await db.Centres.FirstOrDefaultAsync(c => c.Id == centreId, cancellationToken);
        if (centre is null)
        {
            return Result<ReminderTemplateView>.NotFound();
        }

        var changed = centre.ReminderTemplate != own;
        if (changed)
        {
            centre.ReminderTemplate = own;
            centre.UpdatedAtUtc = DateTime.UtcNow;
            audit.Record(AuditActions.ReminderTemplateSet, "Centre", centreId, new { IsDefault = own is null });
        }

        if (centre.ReminderTemplateReviewedAtUtc is null)
        {
            centre.ReminderTemplateReviewedAtUtc = DateTime.UtcNow;
            changed = true;
        }

        if (changed)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return Result<ReminderTemplateView>.Ok(View(own, reviewed: true));
    }

    /// <summary>
    /// The reminder for what a student owes up to this month (charges made early for later
    /// months are not due yet), to the guardian's mobile or else the student's.
    /// </summary>
    public async Task<Result<PaymentReminder>> PrepareAsync(int studentId, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId)
            .Select(s => new { s.Id, s.FullName, s.GuardianName, s.Phone, s.GuardianPhone })
            .FirstOrDefaultAsync(cancellationToken);
        if (student is null)
        {
            return Result<PaymentReminder>.NotFound();
        }

        var currentMonth = Months.Start(clock.Today);
        var owed = await db.MonthlyCharges.AsNoTracking()
            .Where(c => c.StudentId == studentId && c.Month <= currentMonth && c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters > 0)
            .GroupBy(c => c.Month)
            .Select(g => new { Month = g.Key, Remaining = g.Sum(c => c.AmountPiasters - c.DiscountPiasters - c.PaidPiasters) })
            .OrderBy(m => m.Month)
            .ToListAsync(cancellationToken);
        if (owed.Count == 0)
        {
            return Result<PaymentReminder>.Conflict("student", ErrorCodes.NothingOwed);
        }

        var phone = WhatsAppNumber(student.GuardianPhone) ?? WhatsAppNumber(student.Phone);
        if (phone is null)
        {
            return Result<PaymentReminder>.Conflict("phone", ErrorCodes.NoMobile);
        }

        var remaining = owed.Sum(m => m.Remaining);
        var months = owed.Select(m => m.Month).ToList();
        var text = await PaymentTextAsync([student.FullName], student.GuardianName, remaining, months, cancellationToken);

        db.GuardianReminders.Add(LogEntry(currentMonth, phone, remaining, [student.Id], actor));
        audit.Record(AuditActions.PaymentReminderSent, "Student", student.Id, new
        {
            student.FullName,
            RemainingPiasters = remaining,
            Months = months.Select(m => m.ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToList(),
        });
        await db.SaveChangesAsync(cancellationToken);

        return Result<PaymentReminder>.Ok(new PaymentReminder(phone, text, remaining));
    }

    /// <summary>The payment reminder in the centre's wording: siblings' names are joined ("سارة وأحمد").</summary>
    internal async Task<string> PaymentTextAsync(
        IReadOnlyList<string> students, string? guardianName, int remaining, IReadOnlyList<DateOnly> months, CancellationToken cancellationToken)
    {
        var centreId = tenant.CentreId;
        var centre = await db.Centres.AsNoTracking().Where(c => c.Id == centreId)
            .Select(c => new { c.Name, c.Phone, c.ReminderTemplate })
            .FirstAsync(cancellationToken);
        return Render(centre.ReminderTemplate ?? DefaultTemplate, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [StudentName] = string.Join(" و", students),
            [GuardianName] = guardianName ?? "",
            [Amount] = FormatMoney(remaining),
            [MonthsOwed] = FormatMonths(months),
            [CentreName] = centre.Name,
            [CentrePhone] = centre.Phone ?? "",
        });
    }

    /// <summary>A row of the reminder log; the caller saves it.</summary>
    internal static GuardianReminder LogEntry(DateOnly month, string phone, int amount, IEnumerable<int> studentIds, Actor actor) => new()
    {
        Month = month,
        Phone = phone,
        AmountPiasters = amount,
        RecordedByUserId = actor.UserId,
        RecordedByName = actor.Name.Length <= GuardianReminder.UserNameMaxLength ? actor.Name : actor.Name[..GuardianReminder.UserNameMaxLength],
        Students = [.. studentIds.Select(id => new GuardianReminderStudent { StudentId = id })],
    };

    /// <summary>
    /// The reminder about a student's unexcused absences in a month, to the guardian's mobile or
    /// else the student's. Counted like the absence report: only groups the student is still in.
    /// </summary>
    public async Task<Result<AbsenceReminder>> PrepareAbsenceAsync(int studentId, DateOnly month, CancellationToken cancellationToken = default)
    {
        var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId)
            .Select(s => new { s.Id, s.FullName, s.GuardianName, s.Phone, s.GuardianPhone })
            .FirstOrDefaultAsync(cancellationToken);
        if (student is null)
        {
            return Result<AbsenceReminder>.NotFound();
        }

        var report = await absences.ReportAsync(new AbsenceQuery(month, MinAbsences: 1, StudentId: studentId), cancellationToken);
        var row = report.Items.SingleOrDefault();
        if (row is null || row.Absent == 0)
        {
            return Result<AbsenceReminder>.Conflict("student", ErrorCodes.NoAbsences);
        }

        var phone = WhatsAppNumber(student.GuardianPhone) ?? WhatsAppNumber(student.Phone);
        if (phone is null)
        {
            return Result<AbsenceReminder>.Conflict("phone", ErrorCodes.NoMobile);
        }

        var centreId = tenant.CentreId;
        var centre = await db.Centres.AsNoTracking().Where(c => c.Id == centreId)
            .Select(c => new { c.Name, c.Phone })
            .FirstAsync(cancellationToken);
        var groups = row.Groups.Where(g => g.Absent > 0)
            .Select(g => $"{g.GroupName} {SessionsText(g.Absent)}");
        var text = Render(AbsenceTemplate, new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["{ولي_الأمر}"] = student.GuardianName ?? "",
            ["{اسم_الطالب}"] = student.FullName,
            ["{عدد_الحصص}"] = SessionsText(row.Absent),
            ["{الشهر}"] = FormatMonths([report.Month]),
            ["{المجموعات}"] = string.Join("، ", groups),
            [CentreName] = centre.Name,
            [CentrePhone] = centre.Phone ?? "",
        });

        audit.Record(AuditActions.AbsenceReminderSent, "Student", student.Id, new
        {
            student.FullName,
            Month = Months.Format(report.Month),
            row.Absent,
        });
        await db.SaveChangesAsync(cancellationToken);

        return Result<AbsenceReminder>.Ok(new AbsenceReminder(phone, text, row.Absent));
    }

    /// <summary>"حصة واحدة", "حصتين", "3 حصص", "11 حصة".</summary>
    public static string SessionsText(int count) => count switch
    {
        1 => "حصة واحدة",
        2 => "حصتين",
        >= 3 and <= 10 => $"{count.ToString(CultureInfo.InvariantCulture)} حصص",
        _ => $"{count.ToString(CultureInfo.InvariantCulture)} حصة",
    };

    /// <summary>
    /// A stored phone as WhatsApp wants it: an Egyptian mobile (01x…, 11 digits) becomes 201x…;
    /// a number already in international form is kept; anything else (a landline) is null.
    /// </summary>
    public static string? WhatsAppNumber(string? phone)
    {
        if (string.IsNullOrEmpty(phone))
        {
            return null;
        }

        if (EgyptianMobile().IsMatch(phone))
        {
            return "20" + phone[1..];
        }

        return phone.Length is >= 10 and <= 15 && phone[0] != '0' && phone.All(char.IsAsciiDigit) ? phone : null;
    }

    /// <summary>Fills the placeholders; a line left ending in a separator (an empty value) is tidied.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        var text = new StringBuilder(template);
        foreach (var (placeholder, value) in values)
        {
            text.Replace(placeholder, value);
        }

        var lines = text.ToString().Split('\n').Select(line => line.Trim().TrimEnd('-', '—', '،', ',', ':').TrimEnd());
        return string.Join('\n', lines).Trim();
    }

    /// <summary>Like the screens: "1,250 ج.م", "275.50 ج.م".</summary>
    public static string FormatMoney(int piasters)
    {
        var pounds = (piasters / 100).ToString("#,0", CultureInfo.InvariantCulture);
        var rest = piasters % 100;
        return rest == 0 ? $"{pounds} ج.م" : $"{pounds}.{rest:00} ج.م";
    }

    /// <summary>"ديسمبر 2026", "نوفمبر وديسمبر 2026", "ديسمبر 2025 ويناير 2026", or a range for many months.</summary>
    public static string FormatMonths(IReadOnlyList<DateOnly> months)
    {
        ArgumentNullException.ThrowIfNull(months);
        if (months.Count == 0)
        {
            return "";
        }

        string Full(DateOnly m) => $"{MonthNames[m.Month - 1]} {m.Year.ToString(CultureInfo.InvariantCulture)}";
        if (months.Count > MonthsListedOneByOne)
        {
            return $"الشهور من {Full(months[0])} إلى {Full(months[^1])}";
        }

        return months.All(m => m.Year == months[0].Year)
            ? $"{string.Join(" و", months.Select(m => MonthNames[m.Month - 1]))} {months[0].Year.ToString(CultureInfo.InvariantCulture)}"
            : string.Join(" و", months.Select(Full));
    }

    private static ReminderTemplateView View(string? own, bool reviewed) =>
        new(own ?? DefaultTemplate, own is null, DefaultTemplate, Placeholders, reviewed);

    /// <summary>A centre that wrote its own wording reviewed it, even before the review was recorded.</summary>
    public static bool IsReviewed(string? own, DateTime? reviewedAtUtc) => own is not null || reviewedAtUtc is not null;

    /// <summary>Line ends as "\n", without spaces at the ends of lines or of the whole text.</summary>
    internal static string Normalize(string? text) =>
        string.Join('\n', (text ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').Select(l => l.TrimEnd())).Trim();

    [GeneratedRegex("^01[0125][0-9]{8}$")]
    private static partial Regex EgyptianMobile();
}
