using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Attendance;

/// <summary>What is printed on a student's attendance card.</summary>
public sealed record StudentCard(int StudentId, string FullName, string? GradeName, string CardCode);

/// <summary>
/// Attendance cards: each student gets a random numeric code, printed as a QR, that the door scanner
/// reads to record attendance. The code is not the student's id, so cards cannot be made up.
/// </summary>
public sealed class StudentCardService(EduCoreDbContext db, CentreClock clock, AuditLog audit)
{
    /// <summary>The student's card, giving them a code first if they have none (or a new one when <paramref name="renew"/>).</summary>
    public async Task<Result<StudentCard>> CardAsync(int studentId, bool renew = false, CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; ; attempt++)
        {
            var student = await db.Students.Include(s => s.Grade).FirstOrDefaultAsync(s => s.Id == studentId, cancellationToken);
            if (student is null)
            {
                return Result<StudentCard>.NotFound();
            }

            if (student.CardCode is not null && !renew)
            {
                return Result<StudentCard>.Ok(ToCard(student));
            }

            if (renew && student.CardCode is not null)
            {
                audit.Record(AuditActions.CardRenewed, "student", student.Id, new { student.FullName });
            }

            student.CardCode = NewCode();
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return Result<StudentCard>.Ok(ToCard(student));
            }
            catch (DbUpdateException exception) when (DbErrors.IsRace(exception) && attempt < 3)
            {
                // Two requests gave codes at once, or (very rarely) the random code was taken: try again.
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>Cards of the group's active students on today's date, giving codes to those without one.</summary>
    public async Task<Result<IReadOnlyList<StudentCard>>> GroupCardsAsync(int groupId, CancellationToken cancellationToken = default)
    {
        if (!await db.Groups.AnyAsync(g => g.Id == groupId, cancellationToken))
        {
            return Result<IReadOnlyList<StudentCard>>.NotFound();
        }

        for (var attempt = 1; ; attempt++)
        {
            var memberIds = db.Enrollments.Where(e => e.GroupId == groupId).Where(Membership.OnDay(clock.Today)).Select(e => e.StudentId);
            var students = await db.Students.Include(s => s.Grade)
                .Where(s => s.IsActive && memberIds.Contains(s.Id))
                .OrderBy(s => s.FullName).ThenBy(s => s.Id)
                .ToListAsync(cancellationToken);
            foreach (var student in students.Where(s => s.CardCode is null))
            {
                student.CardCode = NewCode();
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return Result<IReadOnlyList<StudentCard>>.Ok(students.Select(ToCard).ToList());
            }
            catch (DbUpdateException exception) when (DbErrors.IsRace(exception) && attempt < 3)
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// Reads what a scanner or the keyboard typed as a card code: digits only (Arabic digits allowed),
    /// spaces ignored. Null when it cannot be a card code.
    /// </summary>
    public static string? ReadCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var digits = new StringBuilder(Student.CardCodeLength);
        foreach (var ch in text)
        {
            if (char.IsDigit(ch))
            {
                digits.Append(((int)char.GetNumericValue(ch)).ToString(CultureInfo.InvariantCulture));
            }
            else if (!char.IsWhiteSpace(ch) && ch != '-')
            {
                return null;
            }
        }

        return digits.Length == Student.CardCodeLength ? digits.ToString() : null;
    }

    private static StudentCard ToCard(Student student) =>
        new(student.Id, student.FullName, student.Grade?.Name, student.CardCode!);

    /// <summary>12 random digits; the first is never 0 so the code keeps its length wherever it is shown.</summary>
    private static string NewCode()
    {
        var code = new StringBuilder(Student.CardCodeLength);
        code.Append((char)('1' + RandomNumberGenerator.GetInt32(9)));
        while (code.Length < Student.CardCodeLength)
        {
            code.Append((char)('0' + RandomNumberGenerator.GetInt32(10)));
        }

        return code.ToString();
    }
}
