using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EduCore.Domain.Attendance;
using EduCore.Domain.Auditing;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Exports;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Exports;

/// <summary>
/// Every list page exports to a CSV file Excel opens as it is: the list's own filters and centre,
/// every matching row, Arabic intact and phones with their leading zero. Money lists are for
/// managers, each list follows its page's feature, and every export is in the audit trail.
/// Each test that downloads makes its own centre, so the shared centres' trails stay as they were.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ListExportTests(ApiFixture fixture)
{
    private const string ArabicName = "أحمد محمود";
    private const string ArabicPhone = "01012345678";
    private const string GuardianPhone = "01198765432";

    private sealed record Centre(int Id, string Slug, BrowserSession Manager, CentreData Data, int ArabicStudentId);

    private sealed record Csv(string FileName, string[] Header, IReadOnlyList<string[]> Rows, string Text)
    {
        public IReadOnlyList<string> Column(string name)
        {
            var index = Array.IndexOf(Header, name);
            Assert.True(index >= 0, $"No column {name}: {string.Join(" | ", Header)}");
            return [.. Rows.Select(r => r[index])];
        }

        public string[] Row(string firstCell) => Rows.Single(r => r[0] == firstCell);

        public string Cell(string[] row, string column) => row[Array.IndexOf(Header, column)];
    }

    // ---- Setup ------------------------------------------------------------------------------------

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        await fixture.KeepPasswordsAsync(host);
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    /// <summary>
    /// A new full-plan centre with a signed-in manager, the fixture's usual rows (a September
    /// charge of 250 with 100 paid by receipt 1), an Arabic student absent twice in September and
    /// an archived student.
    /// </summary>
    private async Task<Centre> CentreAsync(params string[] features)
    {
        int id;
        var slug = "x" + Guid.NewGuid().ToString("N")[..12];
        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        {
            var detail = await ReadAsync<CentreDetail>(
                await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = slug + ".test", planId = Plan.FullId }),
                HttpStatusCode.Created);
            id = detail.Id;
            using var created = await admin.PostAsync(
                $"/api/platform/centres/{id}/managers", new { fullName = "Export Manager", email = $"manager@{slug}.test", password = TestUsers.Password });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        var manager = await SignInAsync(slug + ".test", $"manager@{slug}.test");
        foreach (var feature in features)
        {
            using var response = await manager.SendAsync(HttpMethod.Put, $"/api/features/{feature}", new { enabled = true });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        EduCore.Domain.Centres.Centre entity;
        EduCore.Infrastructure.Identity.ApplicationUser recorder;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == id);
            recorder = await db.Users.SingleAsync(u => u.CentreId == id);
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Export", recorder);
        int arabicId;
        await using (var db = fixture.CreateDbContext(entity))
        {
            var student = new Student
            {
                FullName = ArabicName, Phone = ArabicPhone, GradeId = data.GradeId, GuardianName = "محمود علي", GuardianPhone = GuardianPhone,
                JoinedOn = new DateOnly(2026, 9, 1),
            };
            var archived = new Student { FullName = "طالب مؤرشف", GradeId = data.GradeId, JoinedOn = new DateOnly(2026, 9, 1), IsActive = false };
            db.AddRange(
                student,
                archived,
                new Enrollment { Student = student, GroupId = data.GroupId, EnrolledOn = new DateOnly(2026, 9, 1) },
                new GroupSession { GroupId = data.GroupId, Date = new DateOnly(2026, 9, 12), Records = [new AttendanceRecord { Student = student, Status = AttendanceStatus.Absent }] },
                new GroupSession { GroupId = data.GroupId, Date = new DateOnly(2026, 9, 19), Records = [new AttendanceRecord { Student = student, Status = AttendanceStatus.Absent }] });
            await db.SaveChangesAsync();
            arabicId = student.Id;
        }

        return new Centre(id, slug, manager, data, arabicId);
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

    /// <summary>Reads a download: UTF-8 with a BOM, comma separated, CRLF rows, a header row first.</summary>
    private static async Task<Csv> CsvAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"Got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            Assert.Equal("text/csv", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
            var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            Assert.EndsWith("\r\n", text, StringComparison.Ordinal);
            var rows = Parse(text);
            var fileName = response.Content.Headers.ContentDisposition?.FileNameStar ?? response.Content.Headers.ContentDisposition?.FileName ?? "";
            return new Csv(fileName.Trim('"'), rows[0], [.. rows.Skip(1)], text);
        }
    }

    private static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    cell.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    cell.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ',')
            {
                row.Add(cell.ToString());
                cell.Clear();
            }
            else if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
            {
                row.Add(cell.ToString());
                cell.Clear();
                rows.Add([.. row]);
                row = [];
                i++;
            }
            else
            {
                cell.Append(c);
            }
        }

        return rows;
    }

    private static async Task<(HttpStatusCode Status, string? Code)> ProblemAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            if (body.Length == 0)
            {
                return (response.StatusCode, null);
            }

            using var json = JsonDocument.Parse(body);
            return (response.StatusCode, json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null);
        }
    }

    private async Task<AuditEntry> LastExportAsync(int centreId)
    {
        await using var db = fixture.CreateDbContext();
        return await db.AuditEntries.Where(e => e.CentreId == centreId && e.Action == AuditActions.ListExported).OrderByDescending(e => e.Id).FirstAsync();
    }

    private static string Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTime.UtcNow, CairoZone)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static TimeZoneInfo CairoZone =>
        TimeZoneInfo.TryFindSystemTimeZoneById("Africa/Cairo", out var zone) || TimeZoneInfo.TryFindSystemTimeZoneById("Egypt Standard Time", out zone)
            ? zone
            : TimeZoneInfo.Utc;

    // ---- Students -------------------------------------------------------------------------------

    [Fact]
    public async Task Students_export_keeps_arabic_and_the_leading_zero_and_records_the_export()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        var csv = await CsvAsync(await manager.PostAsync("/api/students/export"));

        Assert.Equal($"students-{centre.Slug}-{Today}.csv", csv.FileName);
        Assert.Equal(["الاسم", "الموبايل", "الصف", "ولي الأمر", "موبايل ولي الأمر", "المجموعات الحالية", "الحالة"], csv.Header);
        Assert.Equal(["Export Student", ArabicName], csv.Column("الاسم").Order(StringComparer.Ordinal));
        var arabic = csv.Row(ArabicName);
        Assert.Equal($"=\"{ArabicPhone}\"", arabic[1]);
        Assert.Equal("محمود علي", arabic[3]);
        Assert.Equal($"=\"{GuardianPhone}\"", arabic[4]);
        Assert.Equal(["1", "نشط"], arabic[5..]);
        Assert.Contains($"\"=\"\"{ArabicPhone}\"\"\"", csv.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Alnoor", csv.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Mostakbal", csv.Text, StringComparison.Ordinal);

        var entry = await LastExportAsync(centre.Id);
        Assert.Equal("Export Manager", entry.ActorName);
        Assert.Equal(ExportLists.Students, entry.EntityRef);
        using var details = JsonDocument.Parse(entry.Details!);
        Assert.Equal(2, details.RootElement.GetProperty("rows").GetInt32());
        Assert.Equal("students", details.RootElement.GetProperty("list").GetString());
        Assert.False(details.RootElement.GetProperty("filters").GetProperty("includeArchived").GetBoolean());
    }

    [Fact]
    public async Task Students_export_applies_the_lists_filters()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        var byName = await CsvAsync(await manager.PostAsync($"/api/students/export?search={Uri.EscapeDataString("أحمد")}"));
        Assert.Equal([ArabicName], byName.Column("الاسم"));

        var byPhonePart = await CsvAsync(await manager.PostAsync("/api/students/export?search=98765"));
        Assert.Equal([ArabicName], byPhonePart.Column("الاسم"));

        var withArchived = await CsvAsync(await manager.PostAsync("/api/students/export?includeArchived=true"));
        Assert.Equal(3, withArchived.Rows.Count);
        Assert.Equal("مؤرشف", withArchived.Row("طالب مؤرشف")[6]);

        var otherGroup = await CsvAsync(await manager.PostAsync("/api/students/export?groupId=999999"));
        Assert.Empty(otherGroup.Rows);
    }

    [Fact]
    public async Task Staff_export_students_but_another_centres_and_the_platform_site_get_nothing()
    {
        // The Alnoor employee may export students (staff list); the file is Alnoor's own.
        using (var employee = await SignInAsync("alnoor.test", "01000000002"))
        {
            var csv = await CsvAsync(await employee.PostAsync("/api/students/export"));
            Assert.Contains("Alnoor Student", csv.Column("الاسم"));
            Assert.DoesNotContain("Mostakbal Student", csv.Column("الاسم"));
            Assert.StartsWith("students-alnoor-", csv.FileName, StringComparison.Ordinal);
        }

        // An Alnoor session sent to another centre's host is not signed in there.
        using (var crossing = await SignInAsync("alnoor.test", "manager@alnoor.test"))
        {
            crossing.Host = "mostakbal.test";
            using var response = await crossing.PostAsync("/api/students/export");
            Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
        }

        using (var anonymous = new BrowserSession(fixture.Factory, "alnoor.test"))
        {
            await anonymous.StartAsync();
            using var response = await anonymous.PostAsync("/api/students/export");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        using (var response = await admin.PostAsync("/api/students/export"))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task Exports_are_posts_only()
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using var response = await manager.GetAsync("/api/students/export");
        Assert.NotEqual(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- Money lists ----------------------------------------------------------------------------

    [Fact]
    public async Task Payments_export_has_pounds_dates_and_arabic_methods_with_the_lists_filters()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        var csv = await CsvAsync(await manager.PostAsync("/api/payments/export?from=2026-09-01&to=2026-09-30&method=1"));
        Assert.Equal($"payments-{centre.Slug}-{Today}.csv", csv.FileName);
        Assert.Equal(["رقم الإيصال", "التاريخ", "الطالب", "المبلغ", "طريقة الدفع", "استلمها", "الحالة", "المردود منها"], csv.Header);
        Assert.Equal(["1", "03/09/2026", "Export Student", "100.00", "نقدي", "Export Manager", "سارية", "0.00"], csv.Rows.Single());

        Assert.Empty((await CsvAsync(await manager.PostAsync("/api/payments/export?from=2026-10-01"))).Rows);
        Assert.Empty((await CsvAsync(await manager.PostAsync("/api/payments/export?method=3"))).Rows);
        Assert.Single((await CsvAsync(await manager.PostAsync("/api/payments/export?search=Export"))).Rows);

        Assert.Equal((HttpStatusCode.BadRequest, null), await ProblemAsync(await manager.PostAsync("/api/payments/export?from=2026-13-01")));
        Assert.Equal((HttpStatusCode.BadRequest, null), await ProblemAsync(await manager.PostAsync("/api/payments/export?method=9")));

        var entry = await LastExportAsync(centre.Id);
        using var details = JsonDocument.Parse(entry.Details!);
        Assert.Equal("payments", details.RootElement.GetProperty("list").GetString());
        Assert.Equal("Export", details.RootElement.GetProperty("filters").GetProperty("search").GetString());
        Assert.Equal(1, details.RootElement.GetProperty("rows").GetInt32());
    }

    [Fact]
    public async Task Charges_export_has_every_amount_in_pounds()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        var csv = await CsvAsync(await manager.PostAsync("/api/charges/export?month=2026-09&status=Unpaid"));
        Assert.Equal(["الطالب", "المجموعة", "الشهر", "الاشتراك", "الخصم", "سبب الخصم", "الصافي", "المدفوع", "الباقي"], csv.Header);
        Assert.Equal(["Export Student", "Export Group", "09/2026", "250.00", "0.00", "", "250.00", "100.00", "150.00"], csv.Rows.Single());

        Assert.Empty((await CsvAsync(await manager.PostAsync("/api/charges/export?status=Paid"))).Rows);
        Assert.Empty((await CsvAsync(await manager.PostAsync("/api/charges/export?month=2026-10"))).Rows);
        Assert.Equal((HttpStatusCode.BadRequest, null), await ProblemAsync(await manager.PostAsync("/api/charges/export?month=2026-13")));
    }

    [Fact]
    public async Task Overdue_export_lists_who_owes_with_phones_as_text()
    {
        var centre = await CentreAsync();
        EduCore.Domain.Centres.Centre entity;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centre.Id);
        }

        await using (var db = fixture.CreateDbContext(entity))
        {
            var student = await db.Students.SingleAsync(s => s.Id == centre.Data.StudentId);
            student.GuardianPhone = GuardianPhone;
            await db.SaveChangesAsync();
        }

        using var manager = centre.Manager;
        var csv = await CsvAsync(await manager.PostAsync("/api/reports/overdue/export"));
        var row = csv.Row("Export Student");
        Assert.Equal($"=\"{GuardianPhone}\"", csv.Cell(row, "موبايل ولي الأمر"));
        Assert.Equal("09/2026", csv.Cell(row, "أقدم شهر"));
        Assert.Equal("150.00", csv.Cell(row, "إجمالي المتأخر"));
        Assert.Single(csv.Rows);
    }

    [Fact]
    public async Task Money_lists_are_for_managers_only()
    {
        using var employee = await SignInAsync("alnoor.test", "01000000002");
        foreach (var path in new[]
        {
            "/api/payments/export", "/api/charges/export", "/api/reports/overdue/export", "/api/expenses/export",
            "/api/payroll/export?month=2026-09", "/api/audit/export",
        })
        {
            using var response = await employee.PostAsync(path);
            Assert.True(response.StatusCode is HttpStatusCode.Forbidden, $"{path}: {response.StatusCode}");
        }
    }

    // ---- Lists behind a feature -----------------------------------------------------------------

    [Fact]
    public async Task Each_export_follows_its_pages_feature()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        // Off by default on a new centre.
        Assert.Equal((HttpStatusCode.Forbidden, "feature_disabled"), await ProblemAsync(await manager.PostAsync("/api/expenses/export")));
        Assert.Equal((HttpStatusCode.Forbidden, "feature_disabled"), await ProblemAsync(await manager.PostAsync("/api/payroll/export?month=2026-09")));

        // On by default, switched off by the manager.
        foreach (var (feature, path) in new[]
        {
            (FeatureKeys.Billing, "/api/payments/export"),
            (FeatureKeys.Attendance, "/api/reports/absences/export"),
            (FeatureKeys.AuditLog, "/api/audit/export"),
        })
        {
            using (var off = await manager.SendAsync(HttpMethod.Put, $"/api/features/{feature}", new { enabled = false }))
            {
                Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            }

            Assert.Equal((HttpStatusCode.Forbidden, "feature_disabled"), await ProblemAsync(await manager.PostAsync(path)));
        }
    }

    [Fact]
    public async Task Expenses_export_has_arabic_categories()
    {
        var centre = await CentreAsync(FeatureKeys.Expenses);
        using var manager = centre.Manager;
        using (var created = await manager.PostAsync("/api/expenses", new { category = 3, amountPiasters = 12550, spentOn = "2026-09-10", description = "فاتورة الكهرباء" }))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        var csv = await CsvAsync(await manager.PostAsync("/api/expenses/export?from=2026-09-01&to=2026-09-30"));
        Assert.Equal(["الرقم", "التاريخ", "البند", "المبلغ", "الوصف", "سجله", "الحالة", "سبب الإلغاء"], csv.Header);
        Assert.Equal(["1", "10/09/2026", "كهرباء ومياه وإنترنت", "125.50", "فاتورة الكهرباء", "Export Manager", "ساري", ""], csv.Rows.Single());
        Assert.Empty((await CsvAsync(await manager.PostAsync("/api/expenses/export?category=1"))).Rows);
    }

    [Fact]
    public async Task Payroll_export_has_a_row_per_group_and_each_teachers_total()
    {
        var centre = await CentreAsync(FeatureKeys.TeacherPayroll);
        using var manager = centre.Manager;
        using (var rule = await manager.SendAsync(
            HttpMethod.Put, $"/api/payroll/rules/{centre.Data.GroupId}", new { kind = 1, percentBasisPoints = 7000, from = "2026-01-01" }))
        {
            Assert.Equal(HttpStatusCode.OK, rule.StatusCode);
        }

        var csv = await CsvAsync(await manager.PostAsync("/api/payroll/export?month=2026-09"));
        Assert.Equal($"payroll-{centre.Slug}-{Today}.csv", csv.FileName);
        Assert.Equal(2, csv.Rows.Count);
        Assert.Equal(["Export Teacher", "Export Group", "09/2026", "70% من المحصل", "1", "100.00"], csv.Rows[0].Take(6));
        Assert.Equal("70.00", csv.Cell(csv.Rows[0], "المستحق"));
        Assert.Equal(["Export Teacher", "الإجمالي"], csv.Rows[1].Take(2));
        Assert.Equal(["70.00", "0.00", "70.00"], csv.Rows[1].TakeLast(3));

        Assert.Equal((HttpStatusCode.BadRequest, null), await ProblemAsync(await manager.PostAsync("/api/payroll/export")));
    }

    [Fact]
    public async Task Absences_export_uses_the_reports_filters()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        var csv = await CsvAsync(await manager.PostAsync("/api/reports/absences/export?month=2026-09&minAbsences=2"));
        var row = csv.Row(ArabicName);
        Assert.Equal($"=\"{GuardianPhone}\"", row[3]);
        Assert.Equal($"=\"{ArabicPhone}\"", row[4]);
        Assert.Equal(["2", "0", "2", "نعم"], row[5..9]);
        Assert.Equal("Export Group", row[10]);
        Assert.Single(csv.Rows);

        Assert.Empty((await CsvAsync(await manager.PostAsync("/api/reports/absences/export?month=2026-09&minAbsences=3"))).Rows);
        Assert.Equal((HttpStatusCode.BadRequest, null), await ProblemAsync(await manager.PostAsync("/api/reports/absences/export?minAbsences=0")));
    }

    [Fact]
    public async Task Audit_export_names_actions_in_arabic_for_the_area_filter()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using (var archived = await manager.PostAsync($"/api/students/{centre.ArabicStudentId}/archive"))
        {
            Assert.True(archived.IsSuccessStatusCode, await archived.Content.ReadAsStringAsync());
        }

        var csv = await CsvAsync(await manager.PostAsync("/api/audit/export?area=students"));
        Assert.Equal(["التاريخ والوقت", "بواسطة", "من إدارة المنصة", "العملية", "الرقم", "التفاصيل"], csv.Header);
        var row = csv.Rows.Single();
        Assert.Matches(@"^\d{2}/\d{2}/\d{4} \d{2}:\d{2}$", row[0]);
        Assert.Equal(["Export Manager", "لا", "أرشفة طالب", centre.ArabicStudentId.ToString(CultureInfo.InvariantCulture)], row[1..5]);

        Assert.Equal((HttpStatusCode.BadRequest, null), await ProblemAsync(await manager.PostAsync("/api/audit/export?area=nope")));

        // The earlier export is in the full trail, by its Arabic name.
        var all = await CsvAsync(await manager.PostAsync("/api/audit/export"));
        Assert.Contains("تصدير قائمة إلى Excel", all.Column("العملية"));
    }

    // ---- Limits ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_list_over_the_cap_is_refused_with_a_clear_error()
    {
        var centre = await CentreAsync();
        await using (var db = fixture.CreateDbContext())
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO [AuditEntries] ([CentreId], [ActorName], [ByPlatform], [Action], [EntityType], [CreatedAtUtc])
                SELECT TOP ({ExportLimits.MaxRows + 1}) {centre.Id}, N'Bulk', 0, N'students.student_created', N'student', SYSUTCDATETIME()
                FROM sys.all_objects a CROSS JOIN sys.all_objects b
                """);
        }

        try
        {
            using var manager = centre.Manager;
            using var response = await manager.PostAsync("/api/audit/export?area=students");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("too_many", json.RootElement.GetProperty("errors").GetProperty("rows")[0].GetString());
        }
        finally
        {
            // The shared database stays small for the tests after this one (the backup round trip).
            await using var db = fixture.CreateDbContext();
            await db.Database.ExecuteSqlAsync($"DELETE FROM [AuditEntries] WHERE [CentreId] = {centre.Id} AND [ActorName] = N'Bulk'");
        }
    }

    [Fact]
    public async Task Exports_are_limited_per_hour()
    {
        await using var limited = fixture.Factory.WithWebHostBuilder(web => web.UseSetting("Security:ListExportsPerHour", "2"));
        using var employee = new BrowserSession(limited, "alnoor.test");
        using (var login = await employee.LoginAsync("01000000002", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        for (var i = 0; i < 2; i++)
        {
            using var allowed = await employee.PostAsync("/api/students/export");
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var throttled = await employee.PostAsync("/api/reports/absences/export");
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
    }

    // ---- Cells ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("01012345678", "\"=\"\"01012345678\"\"\"")]
    [InlineData("+201012345678", "\"=\"\"+201012345678\"\"\"")]
    [InlineData("0101 234", "0101 234")]
    [InlineData("-5", "'-5")]
    [InlineData(null, "")]
    public void Phones_are_kept_as_text(string? phone, string expected) => Assert.Equal(expected, CsvSheet.Phone(phone));

    [Theory]
    [InlineData(35050, "350.50")]
    [InlineData(30000, "300.00")]
    [InlineData(5, "0.05")]
    [InlineData(-1250, "-12.50")]
    public void Money_is_pounds_with_two_decimals(long piasters, string expected) => Assert.Equal(expected, CsvSheet.Money(piasters));

    [Fact]
    public void Dates_are_day_month_year_and_text_is_escaped()
    {
        Assert.Equal("03/09/2026", CsvSheet.Date(new DateOnly(2026, 9, 3)));
        Assert.Equal("09/2026", CsvSheet.Month(new DateOnly(2026, 9, 1)));
        Assert.Equal("\"أحمد، محمود, الابن\"", CsvSheet.Text("أحمد، محمود, الابن"));
        Assert.Equal("'=HYPERLINK(1)", CsvSheet.Text("=HYPERLINK(1)"));
    }

    [Fact]
    public void Every_recorded_action_has_an_arabic_name()
    {
        var actions = typeof(AuditActions).GetFields()
            .Where(f => f.IsLiteral && f.Name != nameof(AuditActions.BillingPrefix))
            .Select(f => (string)f.GetRawConstantValue()!);
        Assert.All(actions, action => Assert.True(ExportNames.Actions.ContainsKey(action), $"No Arabic name for {action}"));
    }
}
