using System.Globalization;
using System.Text;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Attendance;

/// <summary>One attendance card: a student in one group. <see cref="Code"/> is what the QR holds.</summary>
public sealed record StudentCard(
    int StudentId,
    string FullName,
    string? GradeName,
    int GroupId,
    string GroupName,
    string SubjectName,
    string Code);

/// <summary>
/// The code on an attendance card: the student's number, a dash, and the group's number, as
/// "15-3". Digits and a dash only, so a keyboard-style scanner types it the same under any
/// keyboard layout.
/// </summary>
public static class CardCode
{
    public static string Format(int studentNumber, int groupNumber) =>
        string.Create(CultureInfo.InvariantCulture, $"{studentNumber}-{groupNumber}");

    /// <summary>
    /// Reads what a scanner or the keyboard typed (Arabic digits allowed, spaces ignored).
    /// False when it cannot be a card code.
    /// </summary>
    public static bool TryRead(string? text, out int studentNumber, out int groupNumber)
    {
        studentNumber = groupNumber = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var normalised = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (char.IsDigit(ch))
            {
                normalised.Append(((int)char.GetNumericValue(ch)).ToString(CultureInfo.InvariantCulture));
            }
            else if (ch == '-')
            {
                normalised.Append('-');
            }
            else if (!char.IsWhiteSpace(ch))
            {
                return false;
            }
        }

        var parts = normalised.ToString().Split('-');
        return parts.Length == 2
            && parts[0].Length is >= 1 and <= 9
            && parts[1].Length is >= 1 and <= 9
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out studentNumber)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out groupNumber)
            && studentNumber > 0
            && groupNumber > 0;
    }
}

/// <summary>
/// Attendance cards: one per student and group, printed with a QR of <see cref="CardCode"/>.
/// The door scanner reads it to record attendance. Cards only read data; numbers are given when
/// students and groups are added.
/// </summary>
public sealed class StudentCardService(EduCoreDbContext db, CentreClock clock)
{
    /// <summary>The student's cards: one for each group they are in today.</summary>
    public async Task<Result<IReadOnlyList<StudentCard>>> StudentCardsAsync(int studentId, CancellationToken cancellationToken = default)
    {
        if (!await db.Students.AnyAsync(s => s.Id == studentId, cancellationToken))
        {
            return Result<IReadOnlyList<StudentCard>>.NotFound();
        }

        return Result<IReadOnlyList<StudentCard>>.Ok(await CardsAsync(
            db.Enrollments.Where(e => e.StudentId == studentId), cancellationToken));
    }

    /// <summary>Cards of the group's active students today.</summary>
    public async Task<Result<IReadOnlyList<StudentCard>>> GroupCardsAsync(int groupId, CancellationToken cancellationToken = default)
    {
        if (!await db.Groups.AnyAsync(g => g.Id == groupId, cancellationToken))
        {
            return Result<IReadOnlyList<StudentCard>>.NotFound();
        }

        return Result<IReadOnlyList<StudentCard>>.Ok(await CardsAsync(
            db.Enrollments.Where(e => e.GroupId == groupId), cancellationToken));
    }

    private async Task<IReadOnlyList<StudentCard>> CardsAsync(IQueryable<Domain.Students.Enrollment> enrollments, CancellationToken cancellationToken)
    {
        var rows = await enrollments.Where(Membership.OnDay(clock.Today))
            .Where(e => e.Student!.IsActive)
            .Select(e => new
            {
                e.StudentId,
                e.Student!.FullName,
                StudentNumber = e.Student.Number,
                GradeName = e.Student.Grade!.Name,
                e.GroupId,
                GroupName = e.Group!.Name,
                GroupNumber = e.Group.Number,
                SubjectName = e.Group.Subject!.Name,
            })
            .ToListAsync(cancellationToken);
        return rows
            .OrderBy(r => r.FullName, StringComparer.CurrentCulture).ThenBy(r => r.StudentId).ThenBy(r => r.GroupName, StringComparer.CurrentCulture)
            .Select(r => new StudentCard(
                r.StudentId, r.FullName, r.GradeName, r.GroupId, r.GroupName, r.SubjectName, CardCode.Format(r.StudentNumber, r.GroupNumber)))
            .ToList();
    }
}
