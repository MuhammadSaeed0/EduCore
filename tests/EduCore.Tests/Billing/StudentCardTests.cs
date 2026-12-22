using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using EduCore.Domain.Attendance;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Billing;

/// <summary>
/// Attendance cards: a student's random code, printed as a QR, is scanned at the door and marks the
/// student present in the chosen group's session today. Students outside the group are refused,
/// cards of other centres are unknown, and a renewed card makes the old one stop working.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class StudentCardTests(ApiFixture fixture)
{
    private CentreData Own => fixture.Alnoor;

    private static DateOnly Today => new CentreClock(TimeProvider.System).Today;

    private static string TodayText => Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private Task<BrowserSession> ManagerAsync() => SignInAsync("alnoor.test", "manager@alnoor.test");

    private Task<BrowserSession> EmployeeAsync() => SignInAsync("alnoor.test", "01000000002");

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

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private async Task<int> GroupAsync(BrowserSession manager)
    {
        var teacher = (await ReadAsync<TeacherView>(await manager.PostAsync("/api/teachers", new { fullName = Unique("Card Teacher") }), HttpStatusCode.Created)).Id;
        return (await ReadAsync<GroupView>(await manager.PostAsync("/api/groups", new
        {
            name = Unique("Card Group"),
            subjectId = Own.SubjectId,
            gradeId = Own.GradeId,
            teacherId = teacher,
            monthlyFeePiasters = 30000,
        }), HttpStatusCode.Created)).Id;
    }

    private async Task<int> StudentAsync(BrowserSession manager, int? groupId, string enrolledOn = "2021-10-01")
    {
        var student = (await ReadAsync<StudentView>(
            await manager.PostAsync("/api/students", new { fullName = Unique("Card Student"), gradeId = Own.GradeId }), HttpStatusCode.Created)).Id;
        if (groupId is not null)
        {
            await ReadAsync<EnrollmentView>(
                await manager.PostAsync($"/api/groups/{groupId}/enrollments", new { studentId = student, enrolledOn }), HttpStatusCode.Created);
        }

        return student;
    }

    private static async Task<string> CodeAsync(BrowserSession browser, int studentId) =>
        (await ReadAsync<StudentCard>(await browser.GetAsync($"/api/students/{studentId}/card"))).CardCode;

    private static async Task<ScanResult> ScanAsync(BrowserSession browser, int groupId, string code) =>
        await ReadAsync<ScanResult>(await browser.PostAsync($"/api/groups/{groupId}/scan", new { code }));

    private static async Task<SessionView> TodayAsync(BrowserSession browser, int groupId) =>
        await ReadAsync<SessionView>(await browser.GetAsync($"/api/groups/{groupId}/sessions/{TodayText}"));

    [Fact]
    public async Task A_scanned_card_marks_the_student_present_today_and_leaves_the_others_alone()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var scanned = await StudentAsync(manager, group);
        var absent = await StudentAsync(manager, group);
        var unmarked = await StudentAsync(manager, group);
        await ReadAsync<SessionView>(await manager.SendAsync(HttpMethod.Put, $"/api/groups/{group}/sessions/{TodayText}",
            new { notes = "Lesson 4", records = new[] { new { studentId = absent, status = (int)AttendanceStatus.Absent } } }));

        using var employee = await EmployeeAsync();
        var code = await CodeAsync(employee, scanned);
        Assert.Matches("^[1-9][0-9]{11}$", code);
        Assert.Equal(code, await CodeAsync(employee, scanned));

        var first = await ScanAsync(employee, group, code);
        Assert.Equal((ScanOutcome.Present, scanned, 1), (first.Outcome, first.StudentId, first.PresentCount));
        Assert.StartsWith("Card Student", first.StudentName, StringComparison.Ordinal);

        // A second scan (the student passes the scanner twice) changes nothing.
        var again = await ScanAsync(employee, group, code);
        Assert.Equal((ScanOutcome.AlreadyPresent, 1), (again.Outcome, again.PresentCount));

        var sheet = await TodayAsync(employee, group);
        Assert.Equal("Lesson 4", sheet.Notes);
        Assert.Equal(AttendanceStatus.Present, sheet.Students.Single(s => s.StudentId == scanned).Status);
        Assert.Equal(AttendanceStatus.Absent, sheet.Students.Single(s => s.StudentId == absent).Status);
        Assert.Null(sheet.Students.Single(s => s.StudentId == unmarked).Status);

        // Marked absent by hand, then the card is scanned at the door: they came after all.
        var late = await ScanAsync(employee, group, await CodeAsync(employee, absent));
        Assert.Equal((ScanOutcome.Present, 2), (late.Outcome, late.PresentCount));

        // Manual attendance keeps working on the same day's sheet.
        var manual = await ReadAsync<SessionView>(await employee.SendAsync(HttpMethod.Put, $"/api/groups/{group}/sessions/{TodayText}",
            new
            {
                notes = "Lesson 4",
                records = new[]
                {
                    new { studentId = scanned, status = (int)AttendanceStatus.Present },
                    new { studentId = absent, status = (int)AttendanceStatus.Present },
                    new { studentId = unmarked, status = (int)AttendanceStatus.Excused },
                },
            }));
        Assert.Equal(AttendanceStatus.Excused, manual.Students.Single(s => s.StudentId == unmarked).Status);

        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        Assert.Equal(2, await db.AuditEntries.CountAsync(e => e.Action == AuditActions.AttendanceScanned
            && (e.EntityRef == scanned.ToString(CultureInfo.InvariantCulture) || e.EntityRef == absent.ToString(CultureInfo.InvariantCulture))));
    }

    [Fact]
    public async Task A_scan_creates_today_s_session_and_reads_arabic_digits_and_spaces()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var student = await StudentAsync(manager, group);
        var code = await CodeAsync(manager, student);
        Assert.False((await TodayAsync(manager, group)).Exists);

        var arabic = string.Concat(code.Select(c => (char)('٠' + (c - '0'))));
        var typed = arabic[..4] + " " + arabic[4..8] + " " + arabic[8..];
        var result = await ScanAsync(manager, group, typed);

        Assert.Equal(ScanOutcome.Present, result.Outcome);
        var sheet = await TodayAsync(manager, group);
        Assert.True(sheet.Exists);
        Assert.Equal(AttendanceStatus.Present, Assert.Single(sheet.Students).Status);
    }

    [Fact]
    public async Task Students_outside_the_group_today_are_refused_and_nothing_is_recorded()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var otherGroup = await GroupAsync(manager);
        var member = await StudentAsync(manager, group);
        var elsewhere = await StudentAsync(manager, otherGroup);
        var starting = await StudentAsync(manager, group, Today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        var wrongGroup = await ScanAsync(manager, group, await CodeAsync(manager, elsewhere));
        Assert.Equal((ScanOutcome.NotEnrolled, elsewhere), (wrongGroup.Outcome, wrongGroup.StudentId));
        Assert.StartsWith("Card Student", wrongGroup.StudentName, StringComparison.Ordinal);
        Assert.Equal(ScanOutcome.NotEnrolled, (await ScanAsync(manager, group, await CodeAsync(manager, starting))).Outcome);

        Assert.False((await TodayAsync(manager, group)).Exists);
        Assert.Equal(ScanOutcome.Present, (await ScanAsync(manager, group, await CodeAsync(manager, member))).Outcome);
    }

    [Fact]
    public async Task Unknown_codes_other_centres_cards_and_renewed_cards_find_no_one()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var student = await StudentAsync(manager, group);

        foreach (var code in new[] { "", "12345", "abc123456789", "1234567890123" })
        {
            var result = await ScanAsync(manager, group, code);
            Assert.Equal((ScanOutcome.UnknownCard, (int?)null, (string?)null), (result.Outcome, result.StudentId, result.StudentName));
        }

        using (var other = await SignInAsync("mostakbal.test", "manager@mostakbal.test"))
        {
            var otherCode = await CodeAsync(other, fixture.Mostakbal.StudentId);
            Assert.Equal(ScanOutcome.UnknownCard, (await ScanAsync(manager, group, otherCode)).Outcome);
        }

        // Another centre's student and group cannot be reached by id either.
        using (var response = await manager.GetAsync($"/api/students/{fixture.Mostakbal.StudentId}/card"))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using (var response = await manager.PostAsync($"/api/groups/{fixture.Mostakbal.GroupId}/scan", new { code = "123456789012" }))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        // A lost card is replaced: the old code stops working, the new one works.
        var old = await CodeAsync(manager, student);
        var renewed = await ReadAsync<StudentCard>(await manager.PostAsync($"/api/students/{student}/card/renew"));
        Assert.NotEqual(old, renewed.CardCode);
        Assert.Equal(ScanOutcome.UnknownCard, (await ScanAsync(manager, group, old)).Outcome);
        Assert.Equal(ScanOutcome.Present, (await ScanAsync(manager, group, renewed.CardCode)).Outcome);

        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        Assert.Equal(1, await db.AuditEntries.CountAsync(e => e.Action == AuditActions.CardRenewed && e.EntityRef == student.ToString(CultureInfo.InvariantCulture)));
    }

    [Fact]
    public async Task Archived_students_are_refused_and_group_cards_list_the_active_members()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var first = await StudentAsync(manager, group);
        var second = await StudentAsync(manager, group);
        var archived = await StudentAsync(manager, group);
        var code = await CodeAsync(manager, archived);
        using (var response = await manager.PostAsync($"/api/students/{archived}/archive"))
        {
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }

        var refused = await ScanAsync(manager, group, code);
        Assert.Equal((ScanOutcome.StudentArchived, archived), (refused.Outcome, refused.StudentId));

        var cards = await ReadAsync<List<StudentCard>>(await manager.GetAsync($"/api/groups/{group}/cards"));
        Assert.Equal(new[] { first, second }.Order(), cards.Select(c => c.StudentId).Order());
        Assert.All(cards, c => Assert.Matches("^[1-9][0-9]{11}$", c.CardCode));
        Assert.Equal(2, cards.Select(c => c.CardCode).Distinct().Count());
        Assert.Equal(cards.Single(c => c.StudentId == first).CardCode, await CodeAsync(manager, first));
    }

    [Fact]
    public async Task The_site_lets_its_own_pages_use_the_camera_and_nothing_else()
    {
        using var browser = new BrowserSession(fixture.Factory, "alnoor.test");
        using var response = await browser.GetAsync("/api/auth/session");
        var policy = string.Join(",", response.Headers.GetValues("Permissions-Policy"));
        Assert.Contains("camera=(self)", policy, StringComparison.Ordinal);
        Assert.Contains("microphone=()", policy, StringComparison.Ordinal);
        Assert.Contains("geolocation=()", policy, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("123456789012", "123456789012")]
    [InlineData(" 1234 5678 9012 ", "123456789012")]
    [InlineData("1234-5678-9012", "123456789012")]
    [InlineData("١٢٣٤٥٦٧٨٩٠١٢", "123456789012")]
    [InlineData("12345678901", null)]
    [InlineData("1234567890123", null)]
    [InlineData("12345678901a", null)]
    [InlineData(null, null)]
    public void A_card_code_is_twelve_digits_however_it_is_typed(string? typed, string? expected) =>
        Assert.Equal(expected, StudentCardService.ReadCode(typed));
}
