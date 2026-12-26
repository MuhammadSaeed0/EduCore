using EduCore.Infrastructure.Limits;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Students;

public sealed record StudentInput(
    string? FullName,
    string? Phone,
    int GradeId,
    string? GuardianName,
    string? GuardianPhone,
    string? GuardianRelation,
    string? School,
    string? Notes,
    DateOnly? JoinedOn);

public sealed record StudentListItem(
    int Id,
    string FullName,
    string? Phone,
    int GradeId,
    string GradeName,
    string? GuardianName,
    string? GuardianPhone,
    bool IsActive,
    int ActiveGroups);

public sealed record StudentEnrollmentView(int Id, int GroupId, string GroupName, DateOnly EnrolledOn, DateOnly? LeftOn);

public sealed record StudentView(
    int Id,
    string FullName,
    string? Phone,
    int GradeId,
    string GradeName,
    string? GuardianName,
    string? GuardianPhone,
    string? GuardianRelation,
    string? School,
    string? Notes,
    DateOnly JoinedOn,
    bool IsActive,
    IReadOnlyList<StudentEnrollmentView> Enrollments);

public sealed record StudentQuery(
    string? Search = null,
    int? GradeId = null,
    int? GroupId = null,
    bool IncludeArchived = false,
    int Page = 1,
    int PageSize = StudentQuery.DefaultPageSize)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 100;
    public const int MaxPage = 100_000;
}

/// <param name="SameName">The name matches (spelling folded); otherwise only the phone does.</param>
public sealed record SimilarStudent(int Id, string FullName, string? Phone, string GradeName, bool IsActive, bool SameName, bool SamePhone);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed class StudentService(EduCoreDbContext db, CentreClock clock, AuditLog audit, LimitService limits)
{
    public Task<PagedResult<StudentListItem>> ListAsync(StudentQuery query, CancellationToken cancellationToken = default) =>
        ListAsync(query, StudentQuery.MaxPageSize, cancellationToken);

    /// <summary>The list's query with every matching row on one page (up to the export cap; Total tells if more matched).</summary>
    public Task<PagedResult<StudentListItem>> ListAllAsync(StudentQuery query, CancellationToken cancellationToken = default) =>
        ListAsync(query with { Page = 1, PageSize = ExportLimits.MaxRows }, ExportLimits.MaxRows, cancellationToken);

    private async Task<PagedResult<StudentListItem>> ListAsync(StudentQuery query, int maxPageSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var page = Math.Clamp(query.Page, 1, StudentQuery.MaxPage);
        var pageSize = Math.Clamp(query.PageSize, 1, maxPageSize);

        var students = db.Students.AsNoTracking().Where(s => query.IncludeArchived || s.IsActive);

        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            search = search.Length > StudentQuery.MaxSearchLength ? search[..StudentQuery.MaxSearchLength] : search;
            // Digits (any part of a number, spaced or with +20) search the student's and the
            // guardian's phone; anything else searches the name.
            var phone = LoginIdentifier.PhoneSearchDigits(search);
            if (phone is not null)
            {
                var phonePattern = $"%{phone}%";
                students = students.Where(s => EF.Functions.Like(s.Phone!, phonePattern) || EF.Functions.Like(s.GuardianPhone!, phonePattern));
            }
            else
            {
                var namePattern = $"%{EscapeLike(search)}%";
                students = students.Where(s => EF.Functions.Like(s.FullName, namePattern, "\\"));
            }
        }

        if (query.GradeId is { } gradeId)
        {
            students = students.Where(s => s.GradeId == gradeId);
        }

        if (query.GroupId is { } groupId)
        {
            students = students.Where(s => s.Enrollments.Any(e => e.GroupId == groupId && e.LeftOn == null));
        }

        var total = await students.CountAsync(cancellationToken);
        var items = await students
            .OrderBy(s => s.FullName).ThenBy(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(s => new StudentListItem(
                s.Id,
                s.FullName,
                s.Phone,
                s.GradeId,
                s.Grade!.Name,
                s.GuardianName,
                s.GuardianPhone,
                s.IsActive,
                s.Enrollments.Count(e => e.LeftOn == null)))
            .ToListAsync(cancellationToken);

        return new PagedResult<StudentListItem>(items, total, page, pageSize);
    }

    public async Task<Result<StudentView>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        var student = await db.Students.AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new StudentView(
                s.Id,
                s.FullName,
                s.Phone,
                s.GradeId,
                s.Grade!.Name,
                s.GuardianName,
                s.GuardianPhone,
                s.GuardianRelation,
                s.School,
                s.Notes,
                s.JoinedOn,
                s.IsActive,
                s.Enrollments
                    .OrderBy(e => e.LeftOn != null).ThenByDescending(e => e.EnrolledOn)
                    .Select(e => new StudentEnrollmentView(e.Id, e.GroupId, e.Group!.Name, e.EnrolledOn, e.LeftOn))
                    .ToList()))
            .FirstOrDefaultAsync(cancellationToken);
        return student is null ? Result<StudentView>.NotFound() : Result<StudentView>.Ok(student);
    }

    public async Task<Result<StudentView>> SaveAsync(int? id, StudentInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        Student? student = null;
        if (id is not null)
        {
            student = await db.Students.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
            if (student is null)
            {
                return Result<StudentView>.NotFound();
            }
        }

        var errors = new ValidationErrors();
        var fullName = Input.RequiredText(input.FullName, Student.FullNameMaxLength, "fullName", errors);
        var phone = Input.OptionalPhone(input.Phone, "phone", errors);
        var guardianName = Input.OptionalText(input.GuardianName, Student.GuardianNameMaxLength, "guardianName", errors);
        var guardianPhone = Input.OptionalPhone(input.GuardianPhone, "guardianPhone", errors);
        var guardianRelation = Input.OptionalText(input.GuardianRelation, Student.GuardianRelationMaxLength, "guardianRelation", errors);
        var school = Input.OptionalText(input.School, Student.SchoolMaxLength, "school", errors);
        var notes = Input.OptionalText(input.Notes, Student.NotesMaxLength, "notes", errors);

        var gradeActive = await db.Grades.Where(g => g.Id == input.GradeId).Select(g => (bool?)g.IsActive).FirstOrDefaultAsync(cancellationToken);
        if (gradeActive is null)
        {
            errors.Add("gradeId", ErrorCodes.NotFound);
        }
        else if (gradeActive == false && student?.GradeId != input.GradeId)
        {
            errors.Add("gradeId", ErrorCodes.Archived);
        }

        if (errors.Any)
        {
            return Result<StudentView>.Invalid(errors);
        }

        void Apply(Student s)
        {
            s.FullName = fullName;
            s.Phone = phone;
            s.GradeId = input.GradeId;
            s.GuardianName = guardianName;
            s.GuardianPhone = guardianPhone;
            s.GuardianRelation = guardianRelation;
            s.School = school;
            s.Notes = notes;
        }

        if (student is null)
        {
            if (await limits.RefusalAsync(LimitKeys.Students, 1, cancellationToken) is { } refusal)
            {
                return Result<StudentView>.LimitReached(refusal);
            }

            var gradeName = await db.Grades.Where(g => g.Id == input.GradeId).Select(g => g.Name).FirstAsync(cancellationToken);
            var joined = input.JoinedOn ?? clock.Today;
            var created = await audit.AddAsync(
                () =>
                {
                    var s = new Student { JoinedOn = joined };
                    Apply(s);
                    return s;
                },
                AuditActions.StudentCreated, "student", s => s.Id,
                s => new { Name = s.FullName, Grade = gradeName, s.JoinedOn },
                cancellationToken);
            db.ChangeTracker.Clear();
            return await GetAsync(created.Id, cancellationToken);
        }

        if (input.JoinedOn is { } joinedOn)
        {
            student.JoinedOn = joinedOn;
        }

        Apply(student);
        // Only the names of the fields that changed: the entry says what was edited, not the
        // student's personal details.
        var changed = db.Entry(student).Properties
            .Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue))
            .Select(p => char.ToLowerInvariant(p.Metadata.Name[0]) + p.Metadata.Name[1..])
            .ToList();
        audit.Record(AuditActions.StudentUpdated, "student", student.Id, new { Name = student.FullName, Changed = changed });
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(student.Id, cancellationToken);
    }

    public const int MaxSimilar = 5;

    /// <summary>
    /// Students who may be the one being added: the same name (ignoring spaces, tashkeel, tatweel,
    /// letter case and the usual spellings of alef, taa marbuta and yaa) or the same own phone. Only a warning for the desk,
    /// never a block. The guardian's phone is not compared: brothers and sisters share it.
    /// Active students first, at most <see cref="MaxSimilar"/>.
    /// </summary>
    public async Task<IReadOnlyList<SimilarStudent>> SimilarAsync(string? fullName, string? phone, CancellationToken cancellationToken = default)
    {
        var name = NameKey(fullName);
        var number = LoginIdentifier.NormalizePhone(phone);
        if (name.Length == 0 && number is null)
        {
            return [];
        }

        // The same folding as NameKey, in SQL. A binary collation makes REPLACE see the marks,
        // which linguistic collations may ignore; letter case is then folded by LOWER (ToLower
        // here is translated to SQL, so no .NET culture applies).
#pragma warning disable CA1304, CA1311, CA1862
        var students = db.Students.AsNoTracking().Where(s =>
            (number != null && s.Phone == number)
            || (name != "" && EF.Functions.Collate(s.FullName, BinaryCollation)
                .Replace("\u064B", "").Replace("\u064C", "").Replace("\u064D", "").Replace("\u064E", "")
                .Replace("\u064F", "").Replace("\u0650", "").Replace("\u0651", "").Replace("\u0652", "")
                .Replace("\u0670", "").Replace("\u0640", "")
                .Replace("أ", "ا").Replace("إ", "ا").Replace("آ", "ا")
                .Replace("ة", "ه").Replace("ى", "ي").Replace(" ", "").ToLower() == name));
#pragma warning restore CA1304, CA1311, CA1862
        var found = await students
            .OrderByDescending(s => s.IsActive).ThenBy(s => s.FullName).ThenBy(s => s.Id)
            .Take(MaxSimilar)
            .Select(s => new { s.Id, s.FullName, s.Phone, GradeName = s.Grade!.Name, s.IsActive })
            .ToListAsync(cancellationToken);
        return found
            .Select(s => new SimilarStudent(
                s.Id, s.FullName, s.Phone, s.GradeName, s.IsActive,
                name.Length > 0 && NameKey(s.FullName) == name,
                number is not null && s.Phone == number))
            .ToList();
    }

    private const string BinaryCollation = "Latin1_General_100_BIN2";

    /// <summary>Tashkeel (fathatan to sukun, and the dagger alef) and tatweel.</summary>
    private const string IgnoredMarks = "\u064B\u064C\u064D\u064E\u064F\u0650\u0651\u0652\u0670\u0640";

    /// <summary>
    /// A name folded for comparing: no spaces, tashkeel or tatweel, lower case, and one spelling of
    /// alef, taa marbuta and yaa.
    /// </summary>
    internal static string NameKey(string? name)
    {
        var folded = new System.Text.StringBuilder();
        foreach (var c in name ?? "")
        {
            if (char.IsWhiteSpace(c) || IgnoredMarks.Contains(c, StringComparison.Ordinal))
            {
                continue;
            }

            folded.Append(c switch
            {
                'أ' or 'إ' or 'آ' => 'ا',
                'ة' => 'ه',
                'ى' => 'ي',
                _ => char.ToLowerInvariant(c),
            });
        }

        return folded.ToString();
    }

    public async Task<Result<StudentView>> SetActiveAsync(int id, bool active, CancellationToken cancellationToken = default)
    {
        var student = await db.Students.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (student is null)
        {
            return Result<StudentView>.NotFound();
        }

        if (active && !student.IsActive && await limits.ReturnRefusalAsync(LimitKeys.Students, cancellationToken) is { } refusal)
        {
            return Result<StudentView>.LimitReached(refusal);
        }

        if (student.IsActive != active)
        {
            audit.Record(active ? AuditActions.StudentRestored : AuditActions.StudentArchived, "student", student.Id, new { Name = student.FullName });
        }

        student.IsActive = active;

        // An archived student leaves all current groups today, so they stop counting as group members.
        // An enrollment that starts in the future ends on its start date (the database requires LeftOn >= EnrolledOn).
        if (!active)
        {
            var today = clock.Today;
            var open = await db.Enrollments.Where(e => e.StudentId == id && e.LeftOn == null).ToListAsync(cancellationToken);
            foreach (var enrollment in open)
            {
                enrollment.LeftOn = enrollment.EnrolledOn > today ? enrollment.EnrolledOn : today;
            }

            db.WaitingEntries.RemoveRange(await db.WaitingEntries.Where(w => w.StudentId == id).ToListAsync(cancellationToken));
        }

        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    internal static string EscapeLike(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
            .Replace("[", "\\[", StringComparison.Ordinal);
}
