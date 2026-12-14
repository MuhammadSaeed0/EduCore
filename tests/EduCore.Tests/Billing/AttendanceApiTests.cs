using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Attendance;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Attendance;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Billing;

[Collection(ApiCollection.Name)]
public sealed class AttendanceApiTests(ApiFixture fixture)
{
    private CentreData Own => fixture.Alnoor;

    private async Task<BrowserSession> SignInAsync(string login)
    {
        var browser = new BrowserSession(fixture.Factory, "alnoor.test");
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

    private async Task<(int GroupId, int Staying, int Leaving)> ClassAsync(BrowserSession browser)
    {
        var group = await ReadAsync<GroupView>(await browser.PostAsync("/api/groups", new
        {
            name = Unique("Attendance Group"), subjectId = Own.SubjectId, gradeId = Own.GradeId, teacherId = Own.TeacherId, monthlyFeePiasters = 0,
        }), HttpStatusCode.Created);
        async Task<int> StudentAsync(string? leftOn)
        {
            var student = await ReadAsync<StudentView>(
                await browser.PostAsync("/api/students", new { fullName = Unique("Attendance Student"), gradeId = Own.GradeId }), HttpStatusCode.Created);
            var enrollment = await ReadAsync<EnrollmentView>(
                await browser.PostAsync($"/api/groups/{group.Id}/enrollments", new { studentId = student.Id, enrolledOn = "2021-10-01" }), HttpStatusCode.Created);
            if (leftOn is not null)
            {
                await ReadAsync<EnrollmentView>(
                    await browser.PostAsync($"/api/groups/{group.Id}/enrollments/{enrollment.Id}/end", new { leftOn }), HttpStatusCode.OK);
            }

            return student.Id;
        }

        return (group.Id, await StudentAsync(null), await StudentAsync("2021-10-10"));
    }

    private static object Sheet(params (int StudentId, int Status)[] records) =>
        new { notes = "Chapter 3", records = records.Select(r => new { studentId = r.StudentId, status = r.Status }).ToArray() };

    [Fact]
    public async Task Staff_take_attendance_for_the_students_in_the_group_that_day()
    {
        int groupId, staying, leaving;
        // Groups are set up by the manager; attendance is taken by an employee.
        using (var manager = await SignInAsync("manager@alnoor.test"))
        {
            (groupId, staying, leaving) = await ClassAsync(manager);
        }

        using var employee = await SignInAsync("01000000002");

        // The leaving date is the student's last day in the group.
        var lastDay = await ReadAsync<SessionView>(await employee.GetAsync($"/api/groups/{groupId}/sessions/2021-10-10"), HttpStatusCode.OK);
        Assert.False(lastDay.Exists);
        Assert.Equal(new[] { staying, leaving }.Order(), lastDay.Students.Select(s => s.StudentId).Order());
        Assert.All(lastDay.Students, s => Assert.Null(s.Status));
        var dayAfter = await ReadAsync<SessionView>(await employee.GetAsync($"/api/groups/{groupId}/sessions/2021-10-11"), HttpStatusCode.OK);
        Assert.Equal(staying, Assert.Single(dayAfter.Students).StudentId);

        var saved = await ReadAsync<SessionView>(
            await employee.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/2021-10-10", Sheet((staying, 1), (leaving, 2))), HttpStatusCode.OK);
        Assert.True(saved.Exists);
        Assert.Equal("Chapter 3", saved.Notes);
        Assert.Equal(AttendanceStatus.Present, saved.Students.Single(s => s.StudentId == staying).Status);
        Assert.Equal(AttendanceStatus.Absent, saved.Students.Single(s => s.StudentId == leaving).Status);

        // Saving again replaces the sheet.
        var corrected = await ReadAsync<SessionView>(
            await employee.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/2021-10-10", Sheet((staying, 3))), HttpStatusCode.OK);
        Assert.Equal(AttendanceStatus.Excused, corrected.Students.Single(s => s.StudentId == staying).Status);
        Assert.Null(corrected.Students.Single(s => s.StudentId == leaving).Status);

        var sessions = await ReadAsync<List<SessionSummary>>(
            await employee.GetAsync($"/api/groups/{groupId}/sessions?from=2021-10-01&to=2021-10-31"), HttpStatusCode.OK);
        var summary = Assert.Single(sessions);
        Assert.Equal((new DateOnly(2021, 10, 10), 0, 0, 1), (summary.Date, summary.Present, summary.Absent, summary.Excused));

        var history = await ReadAsync<List<StudentAttendanceItem>>(await employee.GetAsync($"/api/students/{staying}/attendance"), HttpStatusCode.OK);
        Assert.Equal((groupId, AttendanceStatus.Excused), (Assert.Single(history).GroupId, history[0].Status));
    }

    [Fact]
    public async Task Attendance_rejects_outsiders_future_days_and_bad_values()
    {
        using var manager = await SignInAsync("manager@alnoor.test");
        var (groupId, staying, leaving) = await ClassAsync(manager);
        var tomorrow = new CentreClock(TimeProvider.System).Today.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        Assert.Contains("not_enrolled", await ErrorCodesAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/2021-10-11", Sheet((leaving, 1))), "records"));
        Assert.Contains("not_enrolled", await ErrorCodesAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/2021-10-11", Sheet((Own.StudentId, 1))), "records"));
        Assert.Contains("duplicated", await ErrorCodesAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/2021-10-11", Sheet((staying, 1), (staying, 2))), "records"));
        Assert.Contains("out_of_range", await ErrorCodesAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/2021-10-11", Sheet((staying, 9))), "records"));
        Assert.Contains("in_future", await ErrorCodesAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/{tomorrow}", Sheet((staying, 1))), "date"));
        Assert.Contains("in_future", await ErrorCodesAsync(await manager.GetAsync($"/api/groups/{groupId}/sessions/{tomorrow}"), "date"));
        Assert.Contains("out_of_range", await ErrorCodesAsync(await manager.GetAsync($"/api/groups/{groupId}/sessions/13-10-2021"), "date"));

        // An archived group keeps its sheets but gets no new ones.
        await ReadAsync<SessionView>(
            await manager.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/2021-10-12", Sheet((staying, 1))), HttpStatusCode.OK);
        await ReadAsync<GroupView>(await manager.PostAsync($"/api/groups/{groupId}/archive"), HttpStatusCode.OK);
        Assert.Contains("archived", await ErrorCodesAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/2021-10-13", Sheet((staying, 1))), "groupId"));
        await ReadAsync<SessionView>(
            await manager.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/2021-10-12", Sheet((staying, 2))), HttpStatusCode.OK);
    }

    // ---- Saving at the same moment ------------------------------------------------------------------
    // The hook stages what a second request saves in between this request's read and its save.

    [Fact]
    public async Task A_sheet_created_at_the_same_moment_is_saved_on_top_of_the_other()
    {
        using var manager = await SignInAsync("manager@alnoor.test");
        var (groupId, staying, leaving) = await ClassAsync(manager);
        fixture.SaveHook.Arm(
            context => context.ChangeTracker.Entries<GroupSession>().Any(e => e.State == EntityState.Added),
            async () =>
            {
                await using var other = fixture.CreateDbContext(fixture.Centres.Alnoor);
                other.GroupSessions.Add(new GroupSession
                {
                    GroupId = groupId,
                    Date = new DateOnly(2021, 10, 5),
                    Records = [new AttendanceRecord { StudentId = leaving, Status = AttendanceStatus.Excused }],
                });
                await other.SaveChangesAsync();
            });
        try
        {
            var saved = await ReadAsync<SessionView>(
                await manager.SendAsync(HttpMethod.Put, $"/api/groups/{groupId}/sessions/2021-10-05", Sheet((staying, 1), (leaving, 2))), HttpStatusCode.OK);
            Assert.Equal(1, fixture.SaveHook.Runs);
            Assert.Equal(
                [(staying, (AttendanceStatus?)AttendanceStatus.Present), (leaving, AttendanceStatus.Absent)],
                saved.Students.OrderBy(s => s.StudentId == leaving).Select(s => (s.StudentId, s.Status)));
        }
        finally
        {
            fixture.SaveHook.Disarm();
        }
    }

    [Fact]
    public async Task A_record_removed_at_the_same_moment_is_saved_again()
    {
        using var manager = await SignInAsync("manager@alnoor.test");
        var (groupId, staying, _) = await ClassAsync(manager);
        var url = $"/api/groups/{groupId}/sessions/2021-10-06";
        await ReadAsync<SessionView>(await manager.SendAsync(HttpMethod.Put, url, Sheet((staying, 1))), HttpStatusCode.OK);

        // Another save drops the student's record while this one is changing it.
        fixture.SaveHook.Arm(
            context => context.ChangeTracker.Entries<AttendanceRecord>().Any(e => e.State == EntityState.Modified),
            async () =>
            {
                await using var other = fixture.CreateDbContext(fixture.Centres.Alnoor);
                await other.AttendanceRecords.Where(r => r.Session!.GroupId == groupId).ExecuteDeleteAsync();
            });
        try
        {
            var saved = await ReadAsync<SessionView>(await manager.SendAsync(HttpMethod.Put, url, Sheet((staying, 2))), HttpStatusCode.OK);
            Assert.Equal(1, fixture.SaveHook.Runs);
            Assert.Equal(AttendanceStatus.Absent, saved.Students.Single(s => s.StudentId == staying).Status);
        }
        finally
        {
            fixture.SaveHook.Disarm();
        }
    }
}
