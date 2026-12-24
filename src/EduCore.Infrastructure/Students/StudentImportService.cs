using System.Security.Cryptography;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Exports;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Students;

/// <summary>
/// The student a row may repeat: one already in the centre (<see cref="StudentId"/>) or an earlier
/// row of the same file (<see cref="Row"/>). A warning, never a block, as when adding one student.
/// </summary>
public sealed record ImportDuplicate(int? StudentId, int? Row, string FullName, bool IsActive, bool SameName, bool SamePhone);

/// <summary>
/// One row of the file as it would be saved. <see cref="Row"/> is its row number in Excel (the
/// header is row 1). Phones are normalised when valid and shown as typed when not.
/// </summary>
public sealed record ImportRow(
    int Row,
    string FullName,
    string? Grade,
    int? GradeId,
    string? Phone,
    string? GuardianName,
    string? GuardianPhone,
    string? Notes,
    IReadOnlyDictionary<string, string[]> Errors,
    ImportDuplicate? Duplicate);

/// <param name="Token">Names this exact file; the import is refused if the file sent with it differs.</param>
/// <param name="UnknownGrades">Grade names in the file that the centre does not have (to add them first).</param>
/// <param name="Room">How many more students the centre's limit allows; null while unlimited.</param>
public sealed record StudentImportPreview(string Token, IReadOnlyList<ImportRow> Rows, IReadOnlyList<string> UnknownGrades, int? Room);

public sealed record StudentImportDone(int Imported);

/// <summary>
/// Adds the centre's students from a CSV file saved from Excel, in two steps: a preview that checks
/// every row with the same rules as adding one student and flags likely duplicates, then the
/// import of the rows the manager chose, all in one transaction or none.
/// </summary>
public sealed class StudentImportService(EduCoreDbContext db, CentreClock clock, AuditLog audit, LimitService limits)
{
    public const int MaxBytes = 1024 * 1024;
    public const int MaxRows = 2000;

    /// <summary>The template's headers, in order. Each column also accepts the other names listed.</summary>
    private static readonly (string Field, string[] Headers)[] Columns =
    [
        ("fullName", ["الاسم", "اسم الطالب"]),
        ("grade", ["الصف", "الصف الدراسي"]),
        ("phone", ["موبايل الطالب", "الموبايل", "رقم الطالب"]),
        ("guardianName", ["اسم ولي الأمر", "ولي الأمر"]),
        ("guardianPhone", ["موبايل ولي الأمر", "رقم ولي الأمر"]),
        ("notes", ["ملاحظات", "ملاحظة"]),
    ];

    private static readonly string[] RequiredColumns = ["fullName", "grade"];

    /// <summary>An empty sheet with the headers, UTF-8 with a BOM so Excel reads the Arabic.</summary>
    public static byte[] Template() => new CsvSheet([.. Columns.Select(c => c.Headers[0])]).ToBytes();

    public async Task<Result<StudentImportPreview>> PreviewAsync(byte[]? file, CancellationToken cancellationToken = default)
    {
        var read = await ReadAsync(file, cancellationToken);
        if (read.Failure is { } failure)
        {
            return failure;
        }

        var room = await limits.RoomAsync(LimitKeys.Students, cancellationToken);
        return Result<StudentImportPreview>.Ok(new StudentImportPreview(read.Token!, read.Rows!, read.UnknownGrades!, room));
    }

    /// <summary>
    /// Saves the chosen <paramref name="rows"/> (Excel row numbers) of the file previewed as
    /// <paramref name="token"/>. Refused as a whole when the file changed, a chosen row has errors
    /// or the students would pass the centre's limit.
    /// </summary>
    public async Task<Result<StudentImportDone>> ImportAsync(
        byte[]? file,
        string? fileName,
        string? token,
        IReadOnlyCollection<int>? rows,
        CancellationToken cancellationToken = default)
    {
        var read = await ReadAsync(file, cancellationToken);
        if (read.Failure is { } failure)
        {
            return failure.As<StudentImportDone>();
        }

        if (!string.Equals(token, read.Token, StringComparison.Ordinal))
        {
            return Result<StudentImportDone>.Invalid("file", ErrorCodes.Changed);
        }

        var chosen = rows?.ToHashSet() ?? [];
        if (chosen.Count == 0)
        {
            return Result<StudentImportDone>.Invalid("rows", ErrorCodes.Required);
        }

        var selected = read.Rows!.Where(r => chosen.Contains(r.Row)).ToList();
        if (selected.Count != chosen.Count)
        {
            return Result<StudentImportDone>.Invalid("rows", ErrorCodes.NotFound);
        }

        if (selected.Any(r => r.Errors.Count > 0))
        {
            return Result<StudentImportDone>.Invalid("rows", ErrorCodes.HasErrors);
        }

        if (await limits.RefusalAsync(LimitKeys.Students, selected.Count, cancellationToken) is { } refusal)
        {
            return Result<StudentImportDone>.LimitReached(refusal);
        }

        var joined = clock.Today;
        var name = fileName is null ? null : Path.GetFileName(fileName);
        var strategy = db.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            var students = selected.Select(r => (Row: r, Student: new Student
            {
                FullName = r.FullName,
                Phone = r.Phone,
                GradeId = r.GradeId!.Value,
                GuardianName = r.GuardianName,
                GuardianPhone = r.GuardianPhone,
                Notes = r.Notes,
                JoinedOn = joined,
            })).ToList();

            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            db.Students.AddRange(students.Select(s => s.Student));
            await db.SaveChangesAsync(cancellationToken);

            // Each student is recorded as when added one at a time, and the import once with its size.
            foreach (var (row, student) in students)
            {
                audit.Record(AuditActions.StudentCreated, "student", student.Id, new { Name = student.FullName, Grade = row.Grade, student.JoinedOn });
            }

            audit.Record(AuditActions.StudentsImported, "import", null, new { Count = students.Count, File = name });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
        db.ChangeTracker.Clear();
        return Result<StudentImportDone>.Ok(new StudentImportDone(selected.Count));
    }

    private sealed record Read(Result<StudentImportPreview>? Failure, string? Token = null, List<ImportRow>? Rows = null, List<string>? UnknownGrades = null);

    private static Read Fail(string field, string code) => new(Result<StudentImportPreview>.Invalid(field, code));

    private async Task<Read> ReadAsync(byte[]? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return Fail("file", ErrorCodes.Required);
        }

        if (file.Length > MaxBytes)
        {
            return Fail("file", ErrorCodes.TooLarge);
        }

        var lines = CsvReader.Parse(CsvReader.Decode(file));
        var header = lines.FirstOrDefault();
        if (header is null)
        {
            return Fail("file", ErrorCodes.Empty);
        }

        // Each field's column by its header, compared as names are (spaces, hamza and the like ignored).
        var columns = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < header.Length; i++)
        {
            var key = StudentService.NameKey(header[i]);
            foreach (var (field, headers) in Columns)
            {
                if (!columns.ContainsKey(field) && headers.Any(h => StudentService.NameKey(h) == key))
                {
                    columns[field] = i;
                }
            }
        }

        var missing = new ValidationErrors();
        foreach (var field in RequiredColumns.Where(f => !columns.ContainsKey(f)))
        {
            missing.Add(field, ErrorCodes.MissingColumn);
        }

        if (missing.Any)
        {
            return new Read(Result<StudentImportPreview>.Invalid(missing));
        }

        // Excel row numbers of the rows that hold anything (blank lines are skipped, not counted).
        var data = lines.Select((cells, index) => (Row: index + 1, Cells: cells))
            .Skip(1)
            .Where(l => l.Cells.Any(c => !string.IsNullOrWhiteSpace(c)))
            .ToList();
        if (data.Count == 0)
        {
            return Fail("file", ErrorCodes.Empty);
        }

        if (data.Count > MaxRows)
        {
            return Fail("rows", ErrorCodes.TooMany);
        }

        var grades = await db.Grades.AsNoTracking().Select(g => new { g.Id, g.Name, g.IsActive }).ToListAsync(cancellationToken);
        var gradesByName = grades
            .OrderByDescending(g => g.IsActive).ThenBy(g => g.Id)
            .GroupBy(g => StudentService.NameKey(g.Name))
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

        var existing = await db.Students.AsNoTracking()
            .OrderByDescending(s => s.IsActive).ThenBy(s => s.Id)
            .Select(s => new { s.Id, s.FullName, s.Phone, s.IsActive })
            .ToListAsync(cancellationToken);
        var existingByPhone = new Dictionary<string, (int Id, string Name, bool Active, string Key)>(StringComparer.Ordinal);
        var existingByName = new Dictionary<string, (int Id, string Name, bool Active, string? Phone)>(StringComparer.Ordinal);
        foreach (var s in existing)
        {
            var key = StudentService.NameKey(s.FullName);
            if (s.Phone is not null)
            {
                existingByPhone.TryAdd(s.Phone, (s.Id, s.FullName, s.IsActive, key));
            }

            existingByName.TryAdd(key, (s.Id, s.FullName, s.IsActive, s.Phone));
        }

        var fileByPhone = new Dictionary<string, (int Row, string Name, string Key)>(StringComparer.Ordinal);
        var fileByName = new Dictionary<string, (int Row, string Name, string? Phone)>(StringComparer.Ordinal);
        var unknown = new List<string>();
        var unknownKeys = new HashSet<string>(StringComparer.Ordinal);
        var rows = new List<ImportRow>(data.Count);

        foreach (var (row, cells) in data)
        {
            string? Cell(string field) =>
                columns.TryGetValue(field, out var index) && index < cells.Length ? Clean(cells[index]) : null;

            var errors = new ValidationErrors();
            var fullName = Input.RequiredText(Cell("fullName"), Student.FullNameMaxLength, "fullName", errors);
            var phoneText = Cell("phone");
            var phone = Phone(phoneText, "phone", errors);
            var guardianName = Input.OptionalText(Cell("guardianName"), Student.GuardianNameMaxLength, "guardianName", errors);
            var guardianPhoneText = Cell("guardianPhone");
            var guardianPhone = Phone(guardianPhoneText, "guardianPhone", errors);
            var notes = Input.OptionalText(Cell("notes"), Student.NotesMaxLength, "notes", errors);

            var gradeText = Input.RequiredText(Cell("grade"), int.MaxValue, "grade", errors);
            int? gradeId = null;
            if (gradeText.Length > 0)
            {
                var gradeKey = StudentService.NameKey(gradeText);
                if (!gradesByName.TryGetValue(gradeKey, out var grade))
                {
                    errors.Add("grade", ErrorCodes.NotFound);
                    if (unknownKeys.Add(gradeKey))
                    {
                        unknown.Add(gradeText);
                    }
                }
                else if (!grade.IsActive)
                {
                    errors.Add("grade", ErrorCodes.Archived);
                }
                else
                {
                    gradeId = grade.Id;
                    gradeText = grade.Name;
                }
            }

            // The same checks as the "similar students" warning: the same own phone or the same
            // name as spelled loosely. A guardian's phone is shared by brothers and sisters.
            ImportDuplicate? duplicate = null;
            var nameKey = StudentService.NameKey(fullName);
            if (phone is not null && existingByPhone.TryGetValue(phone, out var byPhone))
            {
                duplicate = new ImportDuplicate(byPhone.Id, null, byPhone.Name, byPhone.Active, nameKey.Length > 0 && byPhone.Key == nameKey, true);
            }
            else if (nameKey.Length > 0 && existingByName.TryGetValue(nameKey, out var byName))
            {
                duplicate = new ImportDuplicate(byName.Id, null, byName.Name, byName.Active, true, phone is not null && byName.Phone == phone);
            }
            else if (phone is not null && fileByPhone.TryGetValue(phone, out var earlierPhone))
            {
                duplicate = new ImportDuplicate(null, earlierPhone.Row, earlierPhone.Name, true, nameKey.Length > 0 && earlierPhone.Key == nameKey, true);
            }
            else if (nameKey.Length > 0 && fileByName.TryGetValue(nameKey, out var earlierName))
            {
                duplicate = new ImportDuplicate(null, earlierName.Row, earlierName.Name, true, true, phone is not null && earlierName.Phone == phone);
            }

            if (phone is not null)
            {
                fileByPhone.TryAdd(phone, (row, fullName, nameKey));
            }

            if (nameKey.Length > 0)
            {
                fileByName.TryAdd(nameKey, (row, fullName, phone));
            }

            rows.Add(new ImportRow(
                row,
                fullName,
                gradeText.Length > 0 ? gradeText : null,
                gradeId,
                phone ?? NullIfEmpty(phoneText),
                guardianName,
                guardianPhone ?? NullIfEmpty(guardianPhoneText),
                notes,
                errors.ToDictionary(),
                duplicate));
        }

        return new Read(null, Token(file), rows, unknown);
    }

    /// <summary>
    /// A phone as <see cref="Input.OptionalPhone"/> reads it, after undoing what Excel does to
    /// numbers: the ="0100…" formula our exports write, and a leading zero dropped from an
    /// 11-digit mobile number (10 digits starting with 1).
    /// </summary>
    private static string? Phone(string? text, string field, ValidationErrors errors)
    {
        if (text is not null && text.StartsWith("=\"", StringComparison.Ordinal) && text.EndsWith('"') && text.Length >= 3)
        {
            text = text[2..^1];
        }

        var phone = Input.OptionalPhone(text, field, errors);
        return phone is { Length: 10 } && phone[0] == '1' ? "0" + phone : phone;
    }

    /// <summary>Trims a cell and undoes the apostrophe our exports put before =, +, - or @.</summary>
    private static string? Clean(string cell)
    {
        var text = cell.Trim();
        if (text.Length > 1 && text[0] == '\'' && "=+-@".Contains(text[1], StringComparison.Ordinal))
        {
            text = text[1..];
        }

        return text.Length == 0 ? null : text;
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrEmpty(text) ? null : text;

    private static string Token(byte[] file) => Convert.ToHexStringLower(SHA256.HashData(file));
}
