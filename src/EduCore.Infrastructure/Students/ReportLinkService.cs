using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Messaging;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Tenancy;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Students;

/// <param name="Phone">The WhatsApp number in international form, digits only.</param>
/// <param name="Text">The message, link included, ready to send.</param>
/// <param name="Url">The link. It is given once: only its hash is kept.</param>
public sealed record ReportLinkMessage(string Phone, string Text, string Url, DateTime ExpiresAtUtc);

/// <summary>A link that still opens, for the manager's list.</summary>
public sealed record ReportLinkView(int Id, DateOnly Month, string CreatedByName, DateTime CreatedAtUtc, DateTime ExpiresAtUtc);

public sealed record SharedAttendance(string GroupName, int Present, int Absent, int Excused);

public sealed record SharedExam(string GroupName, string Title, DateOnly HeldOn, decimal MaxScore, decimal? Score, bool IsAbsent, decimal? Average);

public sealed record SharedCharge(string GroupName, int NetPiasters, int PaidPiasters, int RemainingPiasters);

public sealed record SharedMoney(IReadOnlyList<SharedCharge> Lines, int DuePiasters, int PaidPiasters, int RemainingPiasters, int ArrearsPiasters);

/// <summary>
/// The guardian's report as a link shows it: what the printed report says and nothing more, so no
/// ids of the student, groups, exams or charges.
/// </summary>
public sealed record SharedReport(
    string FullName,
    string GradeName,
    string? GuardianName,
    DateOnly Month,
    IReadOnlyList<SharedAttendance>? Attendance,
    IReadOnlyList<SharedExam>? Exams,
    SharedMoney? Money);

/// <summary>
/// Links that open one student's monthly report without signing in. The token is 32 random bytes;
/// only its hash is stored, it is looked up through the centre's query filter (so a link opens on
/// its own centre's site only), and unknown, ended and stopped links all answer the same, as do all
/// links while the centre's report_link feature is off.
/// </summary>
public sealed class ReportLinkService(
    EduCoreDbContext db, ITenantContext tenant, StudentReportService reports, FeatureService features, AuditLog audit, TimeProvider time)
{
    public const int DaysOpen = 30;

    /// <summary>32 bytes in base64url. The last character carries four bits, so it is never "-" or "_", which WhatsApp would leave out of the link.</summary>
    private const int TokenLength = 43;

    /// <summary>Makes a new link for the month and the WhatsApp message that carries it.</summary>
    /// <param name="site">The address of the centre's site the staff member is on, e.g. "https://alnoor.com".</param>
    public async Task<Result<ReportLinkMessage>> CreateAsync(int studentId, DateOnly month, string site, Actor actor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId)
            .Select(s => new { s.Id, s.FullName, s.GuardianName, s.Phone, s.GuardianPhone })
            .FirstOrDefaultAsync(cancellationToken);
        if (student is null)
        {
            return Result<ReportLinkMessage>.NotFound();
        }

        var phone = ReminderService.WhatsAppNumber(student.GuardianPhone) ?? ReminderService.WhatsAppNumber(student.Phone);
        if (phone is null)
        {
            return Result<ReportLinkMessage>.Conflict("phone", ErrorCodes.NoMobile);
        }

        var first = Months.Start(month);
        var token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var now = time.GetUtcNow().UtcDateTime;
        var expires = now.AddDays(DaysOpen);
        await audit.AddAsync(
            () => new ReportLink
            {
                StudentId = student.Id,
                Month = first,
                TokenHash = Hash(token),
                CreatedAtUtc = now,
                CreatedByName = actor.Name.Length <= ReportLink.UserNameMaxLength ? actor.Name : actor.Name[..ReportLink.UserNameMaxLength],
                ExpiresAtUtc = expires,
            },
            AuditActions.ReportLinkCreated,
            "ReportLink",
            link => link.Id,
            _ => new { student.FullName, Month = Months.Format(first) },
            cancellationToken);

        var centreId = tenant.CentreId;
        var centre = await db.Centres.AsNoTracking().Where(c => c.Id == centreId)
            .Select(c => new { c.Name, c.Phone })
            .FirstAsync(cancellationToken);
        var url = $"{site}/r/{token}";
        string[] lines =
        [
            string.IsNullOrWhiteSpace(student.GuardianName) ? "السلام عليكم" : $"السلام عليكم {student.GuardianName}",
            $"تقرير {student.FullName} عن شهر {ReminderService.FormatMonths([first])} من الرابط ده:",
            url,
            $"الرابط شغال لمدة {DaysOpen.ToString(CultureInfo.InvariantCulture)} يوم، وبيفتح تقرير الطالب ده بس.",
            string.IsNullOrWhiteSpace(centre.Phone) ? centre.Name : $"{centre.Name} - {centre.Phone}",
        ];
        return Result<ReportLinkMessage>.Ok(new ReportLinkMessage(phone, string.Join('\n', lines), url, expires));
    }

    /// <summary>The student's links that still open, newest first.</summary>
    public async Task<Result<IReadOnlyList<ReportLinkView>>> ListAsync(int studentId, CancellationToken cancellationToken = default)
    {
        if (!await db.Students.AnyAsync(s => s.Id == studentId, cancellationToken))
        {
            return Result<IReadOnlyList<ReportLinkView>>.NotFound();
        }

        return Result<IReadOnlyList<ReportLinkView>>.Ok(await Open().AsNoTracking()
            .Where(l => l.StudentId == studentId)
            .OrderByDescending(l => l.Id)
            .Select(l => new ReportLinkView(l.Id, l.Month, l.CreatedByName, l.CreatedAtUtc, l.ExpiresAtUtc))
            .ToListAsync(cancellationToken));
    }

    /// <summary>Stops a link before its time. One that no longer opens is not found.</summary>
    public async Task<Result<ReportLinkView>> RevokeAsync(int studentId, int id, CancellationToken cancellationToken = default)
    {
        var link = await Open().Include(l => l.Student)
            .FirstOrDefaultAsync(l => l.Id == id && l.StudentId == studentId, cancellationToken);
        if (link is null)
        {
            return Result<ReportLinkView>.NotFound();
        }

        link.RevokedAtUtc = time.GetUtcNow().UtcDateTime;
        audit.Record(AuditActions.ReportLinkRevoked, "ReportLink", link.Id, new { link.Student!.FullName, Month = Months.Format(link.Month) });
        await db.SaveChangesAsync(cancellationToken);
        return Result<ReportLinkView>.Ok(new ReportLinkView(link.Id, link.Month, link.CreatedByName, link.CreatedAtUtc, link.ExpiresAtUtc));
    }

    /// <summary>Whether the token opens a report on this centre's site now.</summary>
    public async Task<bool> OpensAsync(string? token, CancellationToken cancellationToken = default) =>
        await FindAsync(token, cancellationToken) is not null;

    /// <summary>The report behind a token, or null when it opens nothing here.</summary>
    public async Task<SharedReport?> ReadAsync(string? token, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(token, cancellationToken) is not { } link)
        {
            return null;
        }

        var result = await reports.MonthlyAsync(link.StudentId, link.Month, cancellationToken);
        return result.Value is { } r
            ? new SharedReport(
                r.FullName,
                r.GradeName,
                r.GuardianName,
                r.Month,
                r.Attendance?.Select(a => new SharedAttendance(a.GroupName, a.Present, a.Absent, a.Excused)).ToList(),
                r.Exams?.Select(e => new SharedExam(e.GroupName, e.Title, e.HeldOn, e.MaxScore, e.Score, e.IsAbsent, e.Average)).ToList(),
                r.Money is { } m
                    ? new SharedMoney(
                        m.Lines.Select(l => new SharedCharge(l.GroupName, l.NetPiasters, l.PaidPiasters, l.RemainingPiasters)).ToList(),
                        m.DuePiasters, m.PaidPiasters, m.RemainingPiasters, m.ArrearsPiasters)
                    : null)
            : null;
    }

    private async Task<ReportLink?> FindAsync(string? token, CancellationToken cancellationToken)
    {
        if (token is null || token.Length != TokenLength || !tenant.IsResolved
            || !await features.IsEnabledAsync(FeatureKeys.ReportLink, cancellationToken))
        {
            return null;
        }

        var hash = Hash(token);
        return await Open().AsNoTracking().FirstOrDefaultAsync(l => l.TokenHash == hash, cancellationToken);
    }

    /// <summary>The centre's links that have neither ended nor been stopped.</summary>
    private IQueryable<ReportLink> Open()
    {
        var now = time.GetUtcNow().UtcDateTime;
        return db.ReportLinks.Where(l => l.RevokedAtUtc == null && l.ExpiresAtUtc > now);
    }

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
