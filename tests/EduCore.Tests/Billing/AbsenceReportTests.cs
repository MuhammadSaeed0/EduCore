using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Messaging;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Billing;

/// <summary>
/// The month's absence report and the WhatsApp absence reminder: excused and unexcused counted
/// apart, groups the student has left or that are archived left out, runs of absences flagged,
/// one centre only.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AbsenceReportTests(ApiFixture fixture)
{
    private const string Month = "2022-03";
    private const int Present = 1, Absent = 2, Excused = 3;

    private CentreData Own => fixture.Alnoor;

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected)
    {
        using (response)
        {
            Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            var value = await response.Content.ReadFromJsonAsync<T>();
            Assert.NotNull(value);
            return value;
        }
    }

    private static async Task<string[]> ErrorCodesAsync(HttpResponseMessage response, string field)
    {
        using (response)
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private sealed record Setup(int GroupA, int GroupB, int GroupC, int Main, int Left, int Archived, int Once, int ExcusedOnly, string MainName);

    private async Task<Setup> SetUpAsync(BrowserSession manager)
    {
        async Task<int> GroupAsync(string name) => (await ReadAsync<GroupView>(await manager.PostAsync("/api/groups", new
        {
            name = Unique(name), subjectId = Own.SubjectId, gradeId = Own.GradeId, teacherId = Own.TeacherId, monthlyFeePiasters = 0,
        }), HttpStatusCode.Created)).Id;

        async Task<StudentView> StudentAsync(string name, string? guardianPhone) => await ReadAsync<StudentView>(
            await manager.PostAsync("/api/students", new { fullName = Unique(name), gradeId = Own.GradeId, guardianName = "Absence Guardian", guardianPhone }),
            HttpStatusCode.Created);

        async Task<int> EnrollAsync(int group, int student) => (await ReadAsync<EnrollmentView>(
            await manager.PostAsync($"/api/groups/{group}/enrollments", new { studentId = student, enrolledOn = "2022-02-01" }),
            HttpStatusCode.Created)).Id;

        async Task SheetAsync(int group, string date, params (int Student, int Status)[] records) =>
            await ReadAsync<SessionView>(await manager.SendAsync(HttpMethod.Put, $"/api/groups/{group}/sessions/{date}", new
            {
                notes = (string?)null,
                records = records.Select(r => new { studentId = r.Student, status = r.Status }).ToArray(),
            }), HttpStatusCode.OK);

        var a = await GroupAsync("Absence A");
        var b = await GroupAsync("Absence B");
        var c = await GroupAsync("Absence C");
        var main = await StudentAsync("Absence Main", "01012345678");
        var left = (await StudentAsync("Absence Left", "01012345679")).Id;
        var archived = (await StudentAsync("Absence Archived", "01012345670")).Id;
        var once = (await StudentAsync("Absence Once", null)).Id;
        var excusedOnly = (await StudentAsync("Absence Excused", "01012345671")).Id;

        foreach (var student in new[] { main.Id, left, archived, once, excusedOnly })
        {
            await EnrollAsync(a, student);
        }

        await EnrollAsync(b, main.Id);
        await EnrollAsync(c, main.Id);

        // Group A: main is absent twice in a row, then attends, then is excused.
        await SheetAsync(a, "2022-02-26", (main.Id, Absent));
        await SheetAsync(a, "2022-03-05", (main.Id, Absent), (left, Absent), (archived, Absent), (once, Absent), (excusedOnly, Excused));
        await SheetAsync(a, "2022-03-12", (main.Id, Absent), (left, Absent), (archived, Absent), (once, Present));
        await SheetAsync(a, "2022-03-19", (main.Id, Present), (archived, Absent), (once, Present));
        await SheetAsync(a, "2022-03-26", (main.Id, Excused), (archived, Absent), (once, Present));
        // Attending after the month does not count as the month's last attendance.
        await SheetAsync(a, "2022-04-02", (main.Id, Present));
        // Group B: one excused, one unexcused.
        await SheetAsync(b, "2022-03-07", (main.Id, Excused));
        await SheetAsync(b, "2022-03-14", (main.Id, Absent));
        // Group C is archived: its absences go.
        await SheetAsync(c, "2022-03-08", (main.Id, Absent));

        var leftEnrollment = (await ReadAsync<List<EnrollmentView>>(await manager.GetAsync($"/api/groups/{a}/enrollments"), HttpStatusCode.OK))
            .Single(e => e.StudentId == left).Id;
        await ReadAsync<EnrollmentView>(
            await manager.PostAsync($"/api/groups/{a}/enrollments/{leftEnrollment}/end", new { leftOn = "2022-03-15" }), HttpStatusCode.OK);
        await ReadAsync<StudentView>(await manager.PostAsync($"/api/students/{archived}/archive"), HttpStatusCode.OK);
        await ReadAsync<GroupView>(await manager.PostAsync($"/api/groups/{c}/archive"), HttpStatusCode.OK);

        return new Setup(a, b, c, main.Id, left, archived, once, excusedOnly, main.FullName);
    }

    private static string Query(string query) => $"/api/reports/absences?month={Month}{query}";

    [Fact]
    public async Task The_month_counts_excused_and_unexcused_apart_in_the_groups_students_are_still_in()
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        var s = await SetUpAsync(manager);
        int[] mine = [s.Main, s.Left, s.Archived, s.Once, s.ExcusedOnly];

        // The front desk reads it.
        using var employee = await SignInAsync("alnoor.test", "01000000002");
        var report = await ReadAsync<AbsenceReport>(await employee.GetAsync(Query("")), HttpStatusCode.OK);
        Assert.Equal(new DateOnly(2022, 3, 1), report.Month);
        Assert.Equal(2, report.MinAbsences);
        Assert.Equal(2, report.Consecutive);
        var listed = report.Items.Where(i => mine.Contains(i.StudentId)).ToList();
        var row = Assert.Single(listed);
        Assert.Equal(s.Main, row.StudentId);
        Assert.Equal(s.MainName, row.FullName);
        Assert.Equal("Absence Guardian", row.GuardianName);
        Assert.Equal("01012345678", row.GuardianPhone);
        Assert.False(string.IsNullOrEmpty(row.GradeName));
        Assert.Equal(3, row.Absent);
        Assert.Equal(2, row.Excused);
        Assert.Equal(2, row.LongestRun);
        Assert.True(row.Consecutive);
        Assert.Equal(new DateOnly(2022, 3, 19), row.LastPresentOn);
        Assert.Equal(
            [(s.GroupA, 2, 1, 2), (s.GroupB, 1, 1, 1)],
            row.Groups.Select(g => (g.GroupId, g.Absent, g.Excused, g.LongestRun)));

        // Fewer absences, most first; the one-off absence has no run.
        var all = await ReadAsync<AbsenceReport>(await employee.GetAsync(Query("&minAbsences=1")), HttpStatusCode.OK);
        var mineAll = all.Items.Where(i => mine.Contains(i.StudentId)).ToList();
        Assert.Equal([s.Main, s.Once, s.ExcusedOnly], mineAll.Select(i => i.StudentId));
        Assert.Equal([(3, 2, true), (1, 0, false), (0, 1, false)], mineAll.Select(i => (i.Absent, i.Excused, i.Consecutive)));

        var runs = await ReadAsync<AbsenceReport>(await employee.GetAsync(Query("&minAbsences=1&consecutiveOnly=true")), HttpStatusCode.OK);
        Assert.Equal([s.Main], runs.Items.Where(i => mine.Contains(i.StudentId)).Select(i => i.StudentId));

        var longer = await ReadAsync<AbsenceReport>(await employee.GetAsync(Query("&consecutive=3")), HttpStatusCode.OK);
        Assert.False(longer.Items.Single(i => i.StudentId == s.Main).Consecutive);

        // One group only.
        var groupB = await ReadAsync<AbsenceReport>(await employee.GetAsync(Query($"&groupId={s.GroupB}")), HttpStatusCode.OK);
        var inB = Assert.Single(groupB.Items);
        Assert.Equal((s.Main, 1, 1, 1), (inB.StudentId, inB.Absent, inB.Excused, inB.LongestRun));
        Assert.Equal([s.GroupB], inB.Groups.Select(g => g.GroupId));

        // The archived group adds nothing, even asked for by name.
        var groupC = await ReadAsync<AbsenceReport>(await employee.GetAsync(Query($"&groupId={s.GroupC}&minAbsences=1")), HttpStatusCode.OK);
        Assert.Empty(groupC.Items);

        // Months are their own: February's absence and April's attendance are not March's.
        var february = await ReadAsync<AbsenceReport>(await employee.GetAsync($"/api/reports/absences?month=2022-02&minAbsences=1&groupId={s.GroupA}"), HttpStatusCode.OK);
        Assert.Equal((1, 0), february.Items.Where(i => i.StudentId == s.Main).Select(i => (i.Absent, i.Excused)).Single());
    }

    [Theory]
    [InlineData("?month=2022-13", "month")]
    [InlineData("?minAbsences=0", "minAbsences")]
    [InlineData("?minAbsences=32", "minAbsences")]
    [InlineData("?consecutive=1", "consecutive")]
    [InlineData("?consecutive=11", "consecutive")]
    public async Task Out_of_range_choices_are_refused(string query, string field)
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using var response = await manager.GetAsync("/api/reports/absences" + query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("out_of_range", await ErrorCodesAsync(response, field));
    }

    [Fact]
    public async Task Another_centre_sees_none_of_it_and_cannot_message_these_guardians()
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        var s = await SetUpAsync(manager);

        using var other = await SignInAsync("mostakbal.test", "manager@mostakbal.test");
        var theirs = await ReadAsync<AbsenceReport>(await other.GetAsync(Query("&minAbsences=1")), HttpStatusCode.OK);
        Assert.DoesNotContain(theirs.Items, i => i.StudentId == s.Main || i.StudentId == s.Once);
        var byGroup = await ReadAsync<AbsenceReport>(await other.GetAsync(Query($"&groupId={s.GroupA}&minAbsences=1")), HttpStatusCode.OK);
        Assert.Empty(byGroup.Items);
        using var reminder = await other.PostAsync($"/api/students/{s.Main}/absence-reminder?month={Month}");
        Assert.Equal(HttpStatusCode.NotFound, reminder.StatusCode);
    }

    [Fact]
    public async Task The_absence_reminder_counts_unexcused_absences_and_is_recorded()
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        var s = await SetUpAsync(manager);

        using var employee = await SignInAsync("alnoor.test", "01000000002");
        var reminder = await ReadAsync<AbsenceReminder>(
            await employee.PostAsync($"/api/students/{s.Main}/absence-reminder?month={Month}"), HttpStatusCode.OK);
        Assert.Equal("201012345678", reminder.Phone);
        Assert.Equal(3, reminder.Absent);
        Assert.Contains(s.MainName, reminder.Text, StringComparison.Ordinal);
        Assert.Contains("Absence Guardian", reminder.Text, StringComparison.Ordinal);
        Assert.Contains("غاب 3 حصص بدون عذر في مارس 2022", reminder.Text, StringComparison.Ordinal);
        Assert.Contains("حصتين، ", reminder.Text, StringComparison.Ordinal);
        Assert.Contains("حصة واحدة", reminder.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("{", reminder.Text, StringComparison.Ordinal);

        await using (var db = fixture.CreateDbContext(fixture.Centres.Alnoor))
        {
            var entry = await db.AuditEntries.SingleAsync(e => e.Action == AuditActions.AbsenceReminderSent && e.EntityRef == s.Main.ToString(CultureInfo.InvariantCulture));
            Assert.Contains("\"month\":\"2022-03\"", entry.Details, StringComparison.Ordinal);
            Assert.Contains("\"absent\":3", entry.Details, StringComparison.Ordinal);
        }

        // Only excused: nothing to remind about. No mobile: nowhere to send it.
        using (var excused = await employee.PostAsync($"/api/students/{s.ExcusedOnly}/absence-reminder?month={Month}"))
        {
            Assert.Equal(HttpStatusCode.Conflict, excused.StatusCode);
            Assert.Contains("no_absences", await ErrorCodesAsync(excused, "student"));
        }

        using (var noPhone = await employee.PostAsync($"/api/students/{s.Once}/absence-reminder?month={Month}"))
        {
            Assert.Equal(HttpStatusCode.Conflict, noPhone.StatusCode);
            Assert.Contains("no_mobile", await ErrorCodesAsync(noPhone, "phone"));
        }

        // A group the student left does not count towards a reminder either.
        using (var left = await employee.PostAsync($"/api/students/{s.Left}/absence-reminder?month={Month}"))
        {
            Assert.Equal(HttpStatusCode.Conflict, left.StatusCode);
        }
    }

    [Theory]
    [InlineData(1, "حصة واحدة")]
    [InlineData(2, "حصتين")]
    [InlineData(3, "3 حصص")]
    [InlineData(10, "10 حصص")]
    [InlineData(11, "11 حصة")]
    public void Sessions_are_counted_in_arabic(int count, string text) =>
        Assert.Equal(text, ReminderService.SessionsText(count));

    [Fact]
    public void A_run_ends_at_an_excuse_or_attending() =>
        Assert.Equal(3, AbsenceReportService.LongestRun([
            Domain.Attendance.AttendanceStatus.Absent, Domain.Attendance.AttendanceStatus.Absent, Domain.Attendance.AttendanceStatus.Excused,
            Domain.Attendance.AttendanceStatus.Absent, Domain.Attendance.AttendanceStatus.Absent, Domain.Attendance.AttendanceStatus.Absent,
            Domain.Attendance.AttendanceStatus.Present, Domain.Attendance.AttendanceStatus.Absent,
        ]));
}
