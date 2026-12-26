using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Academics;
using EduCore.Domain.Branding;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Messaging;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Setup;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Setup;

/// <summary>
/// The first-run checklist: each step reads only the centre's own active rows, the WhatsApp step
/// follows billing, only managers see it, and it can be hidden for the whole centre once the
/// grades, subjects, a teacher and a scheduled group exist.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SetupTests(ApiFixture fixture)
{
    private sealed record NewCentre(int Id, string Slug, BrowserSession Manager, EduCore.Domain.Centres.Centre Entity);

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        await fixture.KeepPasswordsAsync(host);
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    /// <summary>A brand new centre, as the platform makes it (default grades and subjects only).</summary>
    private async Task<NewCentre> CentreAsync()
    {
        int id;
        var slug = "s" + Guid.NewGuid().ToString("N")[..12];
        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        {
            var detail = await ReadAsync<CentreDetail>(
                await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = slug + ".test", planId = Plan.FullId }),
                HttpStatusCode.Created);
            id = detail.Id;
            using var created = await admin.PostAsync(
                $"/api/platform/centres/{id}/managers", new { fullName = "Setup Manager", email = $"manager@{slug}.test", password = TestUsers.Password });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        await using var db = fixture.CreateDbContext();
        var entity = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == id);
        return new NewCentre(id, slug, await SignInAsync(slug + ".test", $"manager@{slug}.test"), entity);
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

    private static async Task<SetupState> StateAsync(BrowserSession manager) =>
        await ReadAsync<SetupState>(await manager.GetAsync("/api/setup"));

    private static bool Done(SetupState state, string step) => state.Steps.Single(s => s.Key == step).Done;

    private async Task AddAsync(NewCentre centre, Action<EduCore.Infrastructure.Persistence.EduCoreDbContext> add)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        add(db);
        await db.SaveChangesAsync();
    }

    private async Task<(Grade Grade, Subject Subject)> CatalogAsync(NewCentre centre)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        return (await db.Grades.FirstAsync(), await db.Subjects.FirstAsync());
    }

    [Fact]
    public async Task A_new_centre_has_its_catalog_and_nothing_else()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        var state = await StateAsync(manager);

        Assert.Equal(
            [SetupSteps.Grades, SetupSteps.Subjects, SetupSteps.Teacher, SetupSteps.Group, SetupSteps.Enrollment, SetupSteps.Branding, SetupSteps.Reminder],
            state.Steps.Select(s => s.Key));
        Assert.True(Done(state, SetupSteps.Grades));
        Assert.True(Done(state, SetupSteps.Subjects));
        Assert.All(state.Steps.Skip(2), s => Assert.False(s.Done, s.Key));
        Assert.False(state.CanHide);
        Assert.False(state.Hidden);
    }

    [Fact]
    public async Task Each_step_counts_only_active_rows()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var (grade, subject) = await CatalogAsync(centre);

        // Archived rows do not count.
        var oldTeacher = new Teacher { FullName = "Old Teacher", IsActive = false };
        var archivedGroup = new Group
        {
            Name = "Archived Group", SubjectId = subject.Id, GradeId = grade.Id, Teacher = oldTeacher, IsActive = false,
            Schedules = [new GroupSchedule { Day = DayOfWeek.Sunday, StartTime = new TimeOnly(16, 0), EndTime = new TimeOnly(17, 0) }],
        };
        await AddAsync(centre, db => db.AddRange(oldTeacher, archivedGroup));
        var state = await StateAsync(manager);
        Assert.False(Done(state, SetupSteps.Teacher));
        Assert.False(Done(state, SetupSteps.Group));

        // A group without a schedule is not set up yet.
        var teacher = new Teacher { FullName = "Active Teacher" };
        var group = new Group { Name = "Group", SubjectId = subject.Id, GradeId = grade.Id, Teacher = teacher };
        await AddAsync(centre, db => db.AddRange(teacher, group));
        state = await StateAsync(manager);
        Assert.True(Done(state, SetupSteps.Teacher));
        Assert.False(Done(state, SetupSteps.Group));
        Assert.False(state.CanHide);

        await AddAsync(centre, db => db.Add(new GroupSchedule
        {
            GroupId = group.Id, Day = DayOfWeek.Monday, StartTime = new TimeOnly(16, 0), EndTime = new TimeOnly(17, 0),
        }));
        state = await StateAsync(manager);
        Assert.True(Done(state, SetupSteps.Group));
        Assert.True(state.CanHide);

        // Only a current enrollment of an active student in an active group counts.
        var left = new Student { FullName = "Left Student", GradeId = grade.Id, JoinedOn = new DateOnly(2026, 9, 1) };
        var archived = new Student { FullName = "Archived Student", GradeId = grade.Id, JoinedOn = new DateOnly(2026, 9, 1), IsActive = false };
        await AddAsync(centre, db => db.AddRange(
            new Enrollment { Student = left, GroupId = group.Id, EnrolledOn = new DateOnly(2026, 9, 1), LeftOn = new DateOnly(2026, 10, 1) },
            new Enrollment { Student = archived, GroupId = group.Id, EnrolledOn = new DateOnly(2026, 9, 1) }));
        Assert.False(Done(await StateAsync(manager), SetupSteps.Enrollment));

        var student = new Student { FullName = "Student", GradeId = grade.Id, JoinedOn = new DateOnly(2026, 9, 1) };
        await AddAsync(centre, db => db.Add(new Enrollment { Student = student, GroupId = group.Id, EnrolledOn = new DateOnly(2026, 9, 1) }));
        Assert.True(Done(await StateAsync(manager), SetupSteps.Enrollment));

        // A colour (or a logo) is the centre's look.
        await AddAsync(centre, db => db.Add(new CentreBranding { PrimaryColor = "#1d4ed8" }));
        Assert.True(Done(await StateAsync(manager), SetupSteps.Branding));

        // Archiving every grade undoes the step.
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            await db.Grades.ForEachAsync(g => g.IsActive = false);
            await db.SaveChangesAsync();
        }

        state = await StateAsync(manager);
        Assert.False(Done(state, SetupSteps.Grades));
        Assert.False(state.CanHide);
    }

    [Fact]
    public async Task Saving_the_reminder_wording_unchanged_marks_it_reviewed()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        var before = await ReadAsync<ReminderTemplateView>(await manager.GetAsync("/api/reminders/template"));
        Assert.False(before.Reviewed);
        Assert.True(before.IsDefault);

        var saved = await ReadAsync<ReminderTemplateView>(
            await manager.SendAsync(HttpMethod.Put, "/api/reminders/template", new { template = before.DefaultTemplate }));
        Assert.True(saved.Reviewed);
        Assert.True(saved.IsDefault);

        Assert.True((await ReadAsync<ReminderTemplateView>(await manager.GetAsync("/api/reminders/template"))).Reviewed);
        Assert.True(Done(await StateAsync(manager), SetupSteps.Reminder));
    }

    [Fact]
    public async Task The_reminder_step_follows_billing()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using (var off = await manager.SendAsync(HttpMethod.Put, "/api/features/billing", new { enabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        var state = await StateAsync(manager);

        Assert.DoesNotContain(state.Steps, s => s.Key == SetupSteps.Reminder);
        Assert.Equal(6, state.Steps.Count);
    }

    [Fact]
    public async Task The_checklist_hides_for_the_centre_only_once_the_basics_exist()
    {
        var centre = await CentreAsync();
        var other = await CentreAsync();
        using var manager = centre.Manager;
        using var otherManager = other.Manager;

        using (var early = await manager.PostAsync("/api/setup/hide", new { }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, early.StatusCode);
            using var body = JsonDocument.Parse(await early.Content.ReadAsStringAsync());
            Assert.Equal("not_ready", body.RootElement.GetProperty("errors").GetProperty("steps")[0].GetString());
        }

        Assert.False((await StateAsync(manager)).Hidden);

        var (grade, subject) = await CatalogAsync(centre);
        var teacher = new Teacher { FullName = "Teacher" };
        await AddAsync(centre, db => db.Add(new Group
        {
            Name = "Group", SubjectId = subject.Id, GradeId = grade.Id, Teacher = teacher,
            Schedules = [new GroupSchedule { Day = DayOfWeek.Tuesday, StartTime = new TimeOnly(15, 0), EndTime = new TimeOnly(16, 0) }],
        }));

        var hidden = await ReadAsync<SetupState>(await manager.PostAsync("/api/setup/hide", new { }));
        Assert.True(hidden.Hidden);
        Assert.False(hidden.Complete);

        // Stored on the server for the centre: a fresh sign-in still sees it hidden.
        using (var again = await SignInAsync(centre.Slug + ".test", $"manager@{centre.Slug}.test"))
        {
            Assert.True((await StateAsync(again)).Hidden);
        }

        await using (var db = fixture.CreateDbContext())
        {
            Assert.NotNull((await db.Centres.SingleAsync(c => c.Id == centre.Id)).SetupChecklistHiddenAtUtc);
            Assert.Null((await db.Centres.SingleAsync(c => c.Id == other.Id)).SetupChecklistHiddenAtUtc);
        }

        // The other centre's rows and choice are its own.
        var otherState = await StateAsync(otherManager);
        Assert.False(otherState.Hidden);
        Assert.False(Done(otherState, SetupSteps.Teacher));
        Assert.False(Done(otherState, SetupSteps.Group));
    }

    [Fact]
    public async Task Only_managers_of_a_centre_see_the_checklist()
    {
        using (var employee = await SignInAsync("alnoor.test", "01000000002"))
        {
            using var get = await employee.GetAsync("/api/setup");
            Assert.Equal(HttpStatusCode.Forbidden, get.StatusCode);
            using var hide = await employee.PostAsync("/api/setup/hide", new { });
            Assert.Equal(HttpStatusCode.Forbidden, hide.StatusCode);
        }

        using (var anonymous = new BrowserSession(fixture.Factory, "alnoor.test"))
        {
            using var response = await anonymous.GetAsync("/api/setup");
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        {
            using var response = await admin.GetAsync("/api/setup");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
