using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EduCore.Domain.Academics;
using EduCore.Domain.Auditing;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Students;

/// <summary>Reading the file: encodings Excel saves, separators and quoted cells.</summary>
public sealed class CsvReaderTests
{
    private const string Sheet = "الاسم,الصف\r\nأحمد علي,الصف الأول الثانوي\r\n";

    static CsvReaderTests() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    [Fact]
    public void Utf8_is_read_with_or_without_a_bom()
    {
        var plain = Encoding.UTF8.GetBytes(Sheet);
        Assert.Equal(Sheet, CsvReader.Decode(plain));
        Assert.Equal(Sheet, CsvReader.Decode([0xEF, 0xBB, 0xBF, .. plain]));
    }

    [Fact]
    public void Windows_1256_arabic_is_read_when_the_bytes_are_not_utf8()
    {
        var bytes = Encoding.GetEncoding(1256).GetBytes(Sheet);
        Assert.Equal(Sheet, CsvReader.Decode(bytes));
    }

    [Fact]
    public void Utf16_unicode_text_is_read_by_its_bom()
    {
        Assert.Equal(Sheet, CsvReader.Decode([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Sheet)]));
    }

    [Fact]
    public void Quoted_cells_keep_commas_quotes_and_line_breaks()
    {
        var rows = CsvReader.Parse("a,b,c\n\"x, y\",\"he said \"\"hi\"\"\",\"line1\nline2\"\nlast,,\n");
        Assert.Equal(3, rows.Count);
        Assert.Equal(["x, y", "he said \"hi\"", "line1\nline2"], rows[1]);
        Assert.Equal(["last", "", ""], rows[2]);
    }

    [Fact]
    public void The_separator_is_taken_from_the_header_row()
    {
        Assert.Equal(["أ", "ب"], CsvReader.Parse("الاسم;الصف\r\nأ;ب")[1]);
        Assert.Equal(["أ", "ب"], CsvReader.Parse("الاسم\tالصف\r\nأ\tب")[1]);
        Assert.Equal(["أ;1", "ب"], CsvReader.Parse("الاسم,الصف\r\nأ;1,ب")[1]);
    }
}

/// <summary>
/// The student import: every row is checked as one student is, duplicates are flagged, and the
/// chosen rows are saved for the centre of the request only, all of them or none.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class StudentImportTests(ApiFixture fixture)
{
    private const string Header = "الاسم,الصف,موبايل الطالب,اسم ولي الأمر,موبايل ولي الأمر,ملاحظات";
    private const string FirstSecondary = "الصف الأول الثانوي";

    private sealed record NewCentre(int Id, BrowserSession Manager, EduCore.Domain.Centres.Centre Entity);

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        await fixture.KeepPasswordsAsync(host);
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    /// <summary>A brand new centre with the default grades, so counts start from zero.</summary>
    private async Task<NewCentre> CentreAsync()
    {
        int id;
        var slug = "i" + Guid.NewGuid().ToString("N")[..12];
        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        {
            var detail = await ReadAsync<CentreDetail>(
                await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = slug + ".test", planId = Plan.FullId }),
                HttpStatusCode.Created);
            id = detail.Id;
            using var created = await admin.PostAsync(
                $"/api/platform/centres/{id}/managers", new { fullName = "Import Manager", email = $"manager@{slug}.test", password = TestUsers.Password });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        await using var db = fixture.CreateDbContext();
        var entity = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == id);
        return new NewCentre(id, await SignInAsync(slug + ".test", $"manager@{slug}.test"), entity);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using (response)
        {
            Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            var value = await response.Content.ReadFromJsonAsync<T>();
            Assert.NotNull(value);
            return value;
        }
    }

    private static async Task<Dictionary<string, string[]>> ErrorsAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.BadRequest)
    {
        using (response)
        {
            Assert.Equal(expected, response.StatusCode);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return body.RootElement.GetProperty("errors").Deserialize<Dictionary<string, string[]>>()!;
        }
    }

    private static byte[] Utf8(string text) => [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)];

    private static MultipartFormDataContent Form(byte[] file, string? token = null, string? rows = null)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(file);
        content.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(content, "file", "students.csv");
        if (token is not null)
        {
            form.Add(new StringContent(token), "token");
        }

        if (rows is not null)
        {
            form.Add(new StringContent(rows), "rows");
        }

        return form;
    }

    private static Task<HttpResponseMessage> PreviewAsync(BrowserSession browser, byte[] file) =>
        browser.SendAsync(HttpMethod.Post, "/api/students/import/preview", Form(file));

    private static Task<HttpResponseMessage> ImportAsync(BrowserSession browser, byte[] file, string token, IEnumerable<int> rows) =>
        browser.SendAsync(HttpMethod.Post, "/api/students/import", Form(file, token, string.Join(',', rows)));

    private async Task<List<Student>> StudentsAsync(NewCentre centre)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        return await db.Students.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
    }

    [Fact]
    public async Task The_template_has_the_headers_in_utf8_with_a_bom()
    {
        var centre = await CentreAsync();
        using var _ = centre.Manager;
        using var response = await centre.Manager.GetAsync("/api/students/import/template");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        Assert.Equal(Header + "\r\n", Encoding.UTF8.GetString(bytes[3..]));
    }

    [Fact]
    public async Task Every_row_is_checked_as_one_student_and_unknown_grades_are_listed()
    {
        var centre = await CentreAsync();
        using var _ = centre.Manager;
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            var archived = await db.Grades.SingleAsync(g => g.Name == "الصف الثالث الثانوي");
            archived.IsActive = false;
            await db.SaveChangesAsync();
        }

        var file = Utf8(string.Join("\r\n",
            Header,
            "  أحمد   علي  ,الصف الأول الثانوى,٠١٠١٢٣٤٥٦٧٨,محمد علي,+20 111 222 3333,ملاحظة",
            ",الصف الأول الثانوي,01012345679,,,",
            ",,,,,",
            "سارة,الصف السابع,0101,,,",
            "منى,الصف الثالث الثانوي,1012345670,,=\"01112223334\",",
            "خالد,,,,,") + "\r\n");

        var preview = await ReadAsync<StudentImportPreview>(await PreviewAsync(centre.Manager, file));
        Assert.Equal([2, 3, 5, 6, 7], preview.Rows.Select(r => r.Row));
        Assert.Equal(["الصف السابع"], preview.UnknownGrades);
        // An empty centre on the full plan.
        Assert.Equal(800, preview.Room);

        var ahmed = preview.Rows[0];
        Assert.Equal(("أحمد علي", FirstSecondary, "01012345678", "01112223333", "ملاحظة"), (ahmed.FullName, ahmed.Grade, ahmed.Phone, ahmed.GuardianPhone, ahmed.Notes));
        Assert.NotNull(ahmed.GradeId);
        Assert.Empty(ahmed.Errors);

        Assert.Equal(["required"], preview.Rows[1].Errors["fullName"]);
        Assert.Equal(["not_found"], preview.Rows[2].Errors["grade"]);
        Assert.Equal(["invalid_phone"], preview.Rows[2].Errors["phone"]);
        Assert.Equal("0101", preview.Rows[2].Phone);

        // Excel drops the leading zero of a mobile number; our own exports write ="0…".
        var mona = preview.Rows[3];
        Assert.Equal(("01012345670", "01112223334"), (mona.Phone, mona.GuardianPhone));
        Assert.Equal(["archived"], mona.Errors["grade"]);
        Assert.Equal(["required"], preview.Rows[4].Errors["grade"]);
    }

    [Fact]
    public async Task Repeats_of_existing_students_and_of_earlier_rows_are_flagged()
    {
        var centre = await CentreAsync();
        using var _ = centre.Manager;
        int existingId;
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            var grade = await db.Grades.FirstAsync(g => g.Name == FirstSecondary);
            var student = new Student { FullName = "يوسف إبراهيم", Phone = "01099990000", GradeId = grade.Id, JoinedOn = new DateOnly(2026, 9, 1) };
            db.Students.Add(student);
            await db.SaveChangesAsync();
            existingId = student.Id;
        }

        var file = Utf8(string.Join("\r\n",
            Header,
            $"طالب جديد,{FirstSecondary},01099990000,,,",
            $"يوسف ابراهيم,{FirstSecondary},,,,",
            $"ليلى,{FirstSecondary},01055554444,,01000000000,",
            $"ليلي,{FirstSecondary},,,,",
            $"أخت ليلى,{FirstSecondary},01066665555,,01000000000,"));

        var rows = (await ReadAsync<StudentImportPreview>(await PreviewAsync(centre.Manager, file))).Rows;
        Assert.Equal(new ImportDuplicate(existingId, null, "يوسف إبراهيم", true, false, true), rows[0].Duplicate);
        Assert.Equal(new ImportDuplicate(existingId, null, "يوسف إبراهيم", true, true, false), rows[1].Duplicate);
        Assert.Null(rows[2].Duplicate);
        Assert.Equal(new ImportDuplicate(null, 4, "ليلى", true, true, false), rows[3].Duplicate);
        // Sisters share the guardian's phone: not a repeat.
        Assert.Null(rows[4].Duplicate);
        Assert.All(rows, r => Assert.Empty(r.Errors));
    }

    [Fact]
    public async Task Files_that_cannot_be_imported_are_refused_whole()
    {
        var centre = await CentreAsync();
        using var _ = centre.Manager;

        Assert.Equal(["missing_column"], (await ErrorsAsync(await PreviewAsync(centre.Manager, Utf8("الاسم,موبايل\r\nأحمد,0100")))) ["grade"]);
        Assert.Equal(["empty"], (await ErrorsAsync(await PreviewAsync(centre.Manager, Utf8(Header + "\r\n,,\r\n"))))["file"]);
        Assert.Equal(["required"], (await ErrorsAsync(await PreviewAsync(centre.Manager, [])))["file"]);

        var tooMany = new StringBuilder(Header + "\r\n");
        for (var i = 0; i <= StudentImportService.MaxRows; i++)
        {
            tooMany.Append("طالب ").Append(i).Append(',').Append(FirstSecondary).Append("\r\n");
        }

        Assert.Equal(["too_many"], (await ErrorsAsync(await PreviewAsync(centre.Manager, Utf8(tooMany.ToString()))))["rows"]);

        var large = Utf8(Header + "\r\n" + new string('أ', StudentImportService.MaxBytes / 2));
        Assert.Equal(["too_large"], (await ErrorsAsync(await PreviewAsync(centre.Manager, large)))["file"]);
    }

    [Fact]
    public async Task The_chosen_rows_are_saved_for_this_centre_with_the_audit_trail()
    {
        var centre = await CentreAsync();
        using var _ = centre.Manager;
        // A grade only the other centre has is unknown here: grades are matched within the centre.
        var otherGrade = "Mostakbal only " + Guid.NewGuid().ToString("N")[..6];
        await using (var other = fixture.CreateDbContext(fixture.Centres.Mostakbal))
        {
            other.Grades.Add(new Grade { Name = otherGrade, SortOrder = 99 });
            await other.SaveChangesAsync();
        }

        var file = Encoding.GetEncoding(1256).GetBytes(string.Join("\r\n",
            Header,
            $"أحمد,{FirstSecondary},01012345678,محمد,01112223333,",
            $"سارة,{FirstSecondary},,,,",
            $"منى,{otherGrade},,,,",
            $"كريم,{FirstSecondary},,,,"));
        var preview = await ReadAsync<StudentImportPreview>(await PreviewAsync(centre.Manager, file));
        Assert.Equal([otherGrade], preview.UnknownGrades);

        int mostakbalBefore;
        await using (var other = fixture.CreateDbContext(fixture.Centres.Mostakbal))
        {
            mostakbalBefore = await other.Students.CountAsync();
        }

        var done = await ReadAsync<StudentImportDone>(await ImportAsync(centre.Manager, file, preview.Token, [2, 3]));
        Assert.Equal(2, done.Imported);

        var students = await StudentsAsync(centre);
        Assert.Equal(["أحمد", "سارة"], students.Select(s => s.FullName));
        Assert.All(students, s => Assert.Equal(centre.Id, s.CentreId));
        Assert.Equal(("01012345678", "محمد", "01112223333"), (students[0].Phone, students[0].GuardianName, students[0].GuardianPhone));
        Assert.Equal([1, 2], students.Select(s => s.Number));

        await using (var other = fixture.CreateDbContext(fixture.Centres.Mostakbal))
        {
            Assert.Equal(mostakbalBefore, await other.Students.CountAsync());
        }

        await using var db = fixture.CreateDbContext();
        var entries = await db.AuditEntries.AsNoTracking().Where(e => e.CentreId == centre.Id && e.Action.StartsWith("students.")).ToListAsync();
        Assert.Equal(2, entries.Count(e => e.Action == AuditActions.StudentCreated));
        var import = Assert.Single(entries, e => e.Action == AuditActions.StudentsImported);
        Assert.Equal("Import Manager", import.ActorName);
        using var details = JsonDocument.Parse(import.Details!);
        Assert.Equal(2, details.RootElement.GetProperty("count").GetInt32());
        Assert.Equal("students.csv", details.RootElement.GetProperty("file").GetString());
    }

    [Fact]
    public async Task An_import_with_a_bad_row_a_changed_file_or_unknown_rows_saves_nothing()
    {
        var centre = await CentreAsync();
        using var _ = centre.Manager;
        var file = Utf8(string.Join("\r\n", Header, $"أحمد,{FirstSecondary},,,,", $"سارة,الصف السابع,,,,"));
        var preview = await ReadAsync<StudentImportPreview>(await PreviewAsync(centre.Manager, file));

        Assert.Equal(["has_errors"], (await ErrorsAsync(await ImportAsync(centre.Manager, file, preview.Token, [2, 3])))["rows"]);
        Assert.Equal(["not_found"], (await ErrorsAsync(await ImportAsync(centre.Manager, file, preview.Token, [2, 9])))["rows"]);
        Assert.Equal(["required"], (await ErrorsAsync(await ImportAsync(centre.Manager, file, preview.Token, [])))["rows"]);
        var edited = Utf8(string.Join("\r\n", Header, $"أحمد محمود,{FirstSecondary},,,,"));
        Assert.Equal(["changed"], (await ErrorsAsync(await ImportAsync(centre.Manager, edited, preview.Token, [2])))["file"]);

        Assert.Empty(await StudentsAsync(centre));
    }

    [Fact]
    public async Task The_students_limit_refuses_the_whole_import_before_anything_is_saved()
    {
        var centre = await CentreAsync();
        using var _ = centre.Manager;
        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        {
            using var set = await admin.SendAsync(HttpMethod.Put, $"/api/platform/centres/{centre.Id}/limits",
                new { limits = new[] { new { key = LimitKeys.Students, value = 2, isUnlimited = false } } });
            Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        }

        var file = Utf8(string.Join("\r\n", Header, $"أ,{FirstSecondary},,,,", $"ب,{FirstSecondary},,,,", $"ج,{FirstSecondary},,,,"));
        var preview = await ReadAsync<StudentImportPreview>(await PreviewAsync(centre.Manager, file));
        Assert.Equal(2, preview.Room);

        using (var refused = await ImportAsync(centre.Manager, file, preview.Token, [2, 3, 4]))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            using var body = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            Assert.Equal("وصلت للحد المسموح: ٢ طالب. المطلوب إضافة ٣ والمتبقي ٢ فقط، فلم يُضف شيء.", body.RootElement.GetProperty("message").GetString());
        }

        Assert.Empty(await StudentsAsync(centre));
        Assert.Equal(2, (await ReadAsync<StudentImportDone>(await ImportAsync(centre.Manager, file, preview.Token, [2, 3]))).Imported);
    }

    [Fact]
    public async Task A_failure_while_saving_rolls_back_every_student_of_the_import()
    {
        var centre = await CentreAsync();
        using var _ = centre.Manager;
        var file = Utf8(string.Join("\r\n", Header, $"أ,{FirstSecondary},,,,", $"ب,{FirstSecondary},,,,"));
        var preview = await ReadAsync<StudentImportPreview>(await PreviewAsync(centre.Manager, file));

        // The students are saved first and the audit entries second: fail at the second save.
        fixture.SaveHook.Arm(
            context => context.ChangeTracker.Entries<AuditEntry>().Any(e => e.State == EntityState.Added && e.Entity.Action == AuditActions.StudentsImported),
            () => throw new InvalidOperationException("Simulated failure"));
        try
        {
            using var response = await ImportAsync(centre.Manager, file, preview.Token, [2, 3]);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        }
        catch (InvalidOperationException)
        {
            // The test host may rethrow instead of answering 500.
        }
        finally
        {
            fixture.SaveHook.Disarm();
        }

        Assert.Equal(1, fixture.SaveHook.Runs);
        Assert.Empty(await StudentsAsync(centre));
        await using var db = fixture.CreateDbContext();
        Assert.False(await db.AuditEntries.AnyAsync(e => e.CentreId == centre.Id && e.Action.StartsWith("students.")));
    }

    [Fact]
    public async Task Only_managers_import()
    {
        var file = Utf8(Header + "\r\nأحمد," + FirstSecondary);
        using var employee = await SignInAsync("alnoor.test", "01000000002");
        using (var forbidden = await PreviewAsync(employee, file))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        using (var template = await employee.GetAsync("/api/students/import/template"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, template.StatusCode);
        }

        using var visitor = new BrowserSession(fixture.Factory, "alnoor.test");
        await visitor.StartAsync();
        using (var anonymous = await PreviewAsync(visitor, file))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        using var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test");
        using var platform = await PreviewAsync(admin, file);
        Assert.Equal(HttpStatusCode.NotFound, platform.StatusCode);
    }
}
