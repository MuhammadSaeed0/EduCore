using System.Net;
using System.Net.Http.Json;
using EduCore.Infrastructure.Academics;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Academics;

/// <summary>
/// The weekly timetable reads the centre's group list: every active group with its weekly times,
/// never an archived group or another centre's group.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class TimetableTests(ApiFixture fixture)
{
    private static async Task<BrowserSession> SignInAsync(ApiFixture fixture, string host, string login)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private static async Task<GroupView> CreateGroupAsync(BrowserSession browser, CentreData centre, string name, object[] schedules)
    {
        using var response = await browser.PostAsync("/api/groups", new
        {
            name,
            subjectId = centre.SubjectId,
            gradeId = centre.GradeId,
            teacherId = centre.TeacherId,
            monthlyFeePiasters = 20000,
            schedules,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<GroupView>())!;
    }

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    [Fact]
    public async Task Staff_see_every_active_group_with_its_times_and_nothing_archived_or_from_another_centre()
    {
        using var manager = await SignInAsync(fixture, "alnoor.test", "manager@alnoor.test");
        var active = await CreateGroupAsync(manager, fixture.Alnoor, Unique("Timetable Active"),
        [
            new { day = 6, startTime = "16:00:00", endTime = "17:30:00" },
            new { day = 2, startTime = "18:00:00", endTime = "19:30:00" },
        ]);
        var archived = await CreateGroupAsync(manager, fixture.Alnoor, Unique("Timetable Archived"),
        [
            new { day = 0, startTime = "15:00:00", endTime = "16:00:00" },
        ]);
        using (var archive = await manager.PostAsync($"/api/groups/{archived.Id}/archive"))
        {
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        }

        using var other = await SignInAsync(fixture, "mostakbal.test", "manager@mostakbal.test");
        var foreign = await CreateGroupAsync(other, fixture.Mostakbal, Unique("Timetable Foreign"),
        [
            new { day = 6, startTime = "16:00:00", endTime = "17:30:00" },
        ]);

        // The front desk reads the timetable too.
        using var employee = await SignInAsync(fixture, "alnoor.test", "01000000002");
        using var response = await employee.GetAsync("/api/groups");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var groups = (await response.Content.ReadFromJsonAsync<List<GroupView>>())!;

        var shown = Assert.Single(groups, g => g.Id == active.Id);
        Assert.Equal(
            [(DayOfWeek.Tuesday, new TimeOnly(18, 0), new TimeOnly(19, 30)), (DayOfWeek.Saturday, new TimeOnly(16, 0), new TimeOnly(17, 30))],
            shown.Schedules.Select(s => (s.Day, s.StartTime, s.EndTime)));
        Assert.False(string.IsNullOrEmpty(shown.TeacherName));
        Assert.False(string.IsNullOrEmpty(shown.GradeName));
        Assert.False(string.IsNullOrEmpty(shown.SubjectName));
        Assert.DoesNotContain(groups, g => g.Id == archived.Id);
        Assert.DoesNotContain(groups, g => g.Id == foreign.Id || g.Name == foreign.Name);
        Assert.All(groups, g => Assert.True(g.IsActive));

        // The other centre sees its own group and none of these.
        using var otherList = await other.GetAsync("/api/groups");
        var otherGroups = (await otherList.Content.ReadFromJsonAsync<List<GroupView>>())!;
        Assert.Contains(otherGroups, g => g.Id == foreign.Id);
        Assert.DoesNotContain(otherGroups, g => g.Id == active.Id || g.Id == archived.Id);
    }
}
