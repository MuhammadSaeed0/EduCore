using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using EduCore.Domain.Attendance;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Auditing;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Billing;

/// <summary>
/// Attendance cards: one per student and group, with the code "student number-group number"
/// printed as a QR. Scanned at the door, it marks the student present in the chosen group's session
/// today. Cards of other groups or students outside the group are refused, and other centres'
/// numbers find no one here.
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

    private static async Task<List<StudentCard>> CardsAsync(BrowserSession browser, int studentId) =>
        await ReadAsync<List<StudentCard>>(await browser.GetAsync($"/api/students/{studentId}/cards"));

    private static async Task<string> CodeAsync(BrowserSession browser, int studentId, int groupId) =>
        (await CardsAsync(browser, studentId)).Single(c => c.GroupId == groupId).Code;

    private static async Task<ScanResult> ScanAsync(BrowserSession browser, int groupId, string code) =>
        await ReadAsync<ScanResult>(await browser.PostAsync($"/api/groups/{groupId}/scan", new { code }));

    private static async Task<SessionView> TodayAsync(BrowserSession browser, int groupId) =>
        await ReadAsync<SessionView>(await browser.GetAsync($"/api/groups/{groupId}/sessions/{TodayText}"));

    private async Task<(int Student, int Group)> NumbersAsync(int studentId, int groupId)
    {
        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        return (await db.Students.Where(s => s.Id == studentId).Select(s => s.Number).SingleAsync(),
            await db.Groups.Where(g => g.Id == groupId).Select(g => g.Number).SingleAsync());
    }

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
        var code = await CodeAsync(employee, scanned, group);
        var (studentNumber, groupNumber) = await NumbersAsync(scanned, group);
        Assert.Equal($"{studentNumber}-{groupNumber}", code);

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
        var late = await ScanAsync(employee, group, await CodeAsync(employee, absent, group));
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
    public async Task Each_group_has_its_own_card_and_another_group_s_card_is_refused()
    {
        using var manager = await ManagerAsync();
        var maths = await GroupAsync(manager);
        var physics = await GroupAsync(manager);
        var student = await StudentAsync(manager, maths);
        await ReadAsync<EnrollmentView>(
            await manager.PostAsync($"/api/groups/{physics}/enrollments", new { studentId = student, enrolledOn = "2021-10-01" }), HttpStatusCode.Created);

        var cards = await CardsAsync(manager, student);
        Assert.Equal(new[] { maths, physics }.Order(), cards.Select(c => c.GroupId).Order());
        Assert.Equal(2, cards.Select(c => c.Code).Distinct().Count());
        var (studentNumber, _) = await NumbersAsync(student, maths);
        Assert.All(cards, c => Assert.StartsWith($"{studentNumber}-", c.Code, StringComparison.Ordinal));
        Assert.All(cards, c => Assert.False(string.IsNullOrEmpty(c.SubjectName)));

        // The physics card scanned at the maths group: refused, naming the card's group.
        var physicsCard = cards.Single(c => c.GroupId == physics);
        var wrong = await ScanAsync(manager, maths, physicsCard.Code);
        Assert.Equal((ScanOutcome.WrongGroup, student, physicsCard.GroupName), (wrong.Outcome, wrong.StudentId, wrong.CardGroupName));
        Assert.False((await TodayAsync(manager, maths)).Exists);

        Assert.Equal(ScanOutcome.Present, (await ScanAsync(manager, physics, physicsCard.Code)).Outcome);
        Assert.Equal(ScanOutcome.Present, (await ScanAsync(manager, maths, cards.Single(c => c.GroupId == maths).Code)).Outcome);
    }

    [Fact]
    public async Task A_scan_creates_today_s_session_and_reads_arabic_digits_and_spaces()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var student = await StudentAsync(manager, group);
        var code = await CodeAsync(manager, student, group);
        Assert.False((await TodayAsync(manager, group)).Exists);

        var arabic = string.Concat(code.Select(c => char.IsDigit(c) ? (char)('٠' + (c - '0')) : c));
        var result = await ScanAsync(manager, group, " " + arabic.Replace("-", " - ", StringComparison.Ordinal) + " ");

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
        var member = await StudentAsync(manager, group);
        var outsider = await StudentAsync(manager, null);
        var starting = await StudentAsync(manager, group, Today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        // A card made up with the group's number and a student who is not in it.
        var (outsiderNumber, groupNumber) = await NumbersAsync(outsider, group);
        var refused = await ScanAsync(manager, group, $"{outsiderNumber}-{groupNumber}");
        Assert.Equal((ScanOutcome.NotEnrolled, outsider), (refused.Outcome, refused.StudentId));
        Assert.StartsWith("Card Student", refused.StudentName, StringComparison.Ordinal);
        var (startingNumber, _) = await NumbersAsync(starting, group);
        Assert.Equal(ScanOutcome.NotEnrolled, (await ScanAsync(manager, group, $"{startingNumber}-{groupNumber}")).Outcome);
        Assert.Empty(await CardsAsync(manager, outsider));

        Assert.False((await TodayAsync(manager, group)).Exists);
        Assert.Equal(ScanOutcome.Present, (await ScanAsync(manager, group, await CodeAsync(manager, member, group))).Outcome);
    }

    [Fact]
    public async Task Unknown_numbers_and_other_centres_find_no_one()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var student = await StudentAsync(manager, group);
        var (studentNumber, groupNumber) = await NumbersAsync(student, group);

        foreach (var code in new[] { "", "12", "1-", "-1", "0-1", "1-2-3", "abc-1", $"{studentNumber}-999999", $"999999-{groupNumber}" })
        {
            var result = await ScanAsync(manager, group, code);
            Assert.True(result.Outcome == ScanOutcome.UnknownCard, $"{code}: {result.Outcome}");
            Assert.Null(result.StudentName);
        }

        using (var other = await SignInAsync("mostakbal.test", "manager@mostakbal.test"))
        {
            var otherCard = Assert.Single(await CardsAsync(other, fixture.Mostakbal.StudentId));
            Assert.Equal(fixture.Mostakbal.GroupId, otherCard.GroupId);

            // The same numbers mean another student (or no one) here; Mostakbal's student is never found.
            var here = await ScanAsync(manager, group, otherCard.Code);
            Assert.NotEqual(fixture.Mostakbal.StudentId, here.StudentId);
        }

        using (var response = await manager.GetAsync($"/api/students/{fixture.Mostakbal.StudentId}/cards"))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using (var response = await manager.GetAsync($"/api/groups/{fixture.Mostakbal.GroupId}/cards"))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using (var response = await manager.PostAsync($"/api/groups/{fixture.Mostakbal.GroupId}/scan", new { code = "1-1" }))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task Archived_students_are_refused_and_group_cards_list_the_active_members()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var first = await StudentAsync(manager, group);
        var second = await StudentAsync(manager, group);
        var archived = await StudentAsync(manager, group);
        var code = await CodeAsync(manager, archived, group);
        using (var response = await manager.PostAsync($"/api/students/{archived}/archive"))
        {
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        }

        var refused = await ScanAsync(manager, group, code);
        Assert.Equal((ScanOutcome.StudentArchived, archived), (refused.Outcome, refused.StudentId));

        var cards = await ReadAsync<List<StudentCard>>(await manager.GetAsync($"/api/groups/{group}/cards"));
        Assert.Equal(new[] { first, second }.Order(), cards.Select(c => c.StudentId).Order());
        Assert.All(cards, c => Assert.Equal(group, c.GroupId));
        Assert.Equal(cards.Single(c => c.StudentId == first).Code, await CodeAsync(manager, first, group));
    }

    [Fact]
    public async Task Students_and_groups_are_numbered_from_one_in_each_centre_even_when_added_together()
    {
        using var manager = await ManagerAsync();
        var created = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => StudentAsync(manager, null)));

        await using var db = fixture.CreateDbContext();
        foreach (var centre in new[] { fixture.Centres.Alnoor.Id, fixture.Centres.Mostakbal.Id })
        {
            var students = await db.Students.IgnoreQueryFilters().Where(s => s.CentreId == centre).Select(s => s.Number).ToListAsync();
            Assert.Equal(Enumerable.Range(1, students.Count), students.Order());
            var groups = await db.Groups.IgnoreQueryFilters().Where(g => g.CentreId == centre).Select(g => g.Number).ToListAsync();
            Assert.Equal(Enumerable.Range(1, groups.Count), groups.Order());
        }

        var numbers = await db.Students.IgnoreQueryFilters().Where(s => created.Contains(s.Id)).Select(s => s.Number).ToListAsync();
        Assert.Equal(created.Length, numbers.Distinct().Count());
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
    [InlineData("15-3", 15, 3)]
    [InlineData(" 15 - 3 ", 15, 3)]
    [InlineData("١٥-٣", 15, 3)]
    [InlineData("1-1", 1, 1)]
    [InlineData("15", 0, 0)]
    [InlineData("15-", 0, 0)]
    [InlineData("0-3", 0, 0)]
    [InlineData("15-3-1", 0, 0)]
    [InlineData("15/3", 0, 0)]
    [InlineData("1234567890-1", 0, 0)]
    [InlineData(null, 0, 0)]
    public void A_card_code_is_a_student_number_and_a_group_number(string? typed, int student, int group)
    {
        var read = CardCode.TryRead(typed, out var studentNumber, out var groupNumber);
        Assert.Equal(student > 0, read);
        if (read)
        {
            Assert.Equal((student, group), (studentNumber, groupNumber));
            Assert.Equal($"{student}-{group}", CardCode.Format(student, group));
        }
    }
}
