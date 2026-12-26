using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Limits;

/// <summary>
/// Per-centre limits set by the platform: checked on the server before anything is added,
/// refused as a whole for bulk requests, never deleting anything, and out of a centre's reach.
/// Each test creates its own centre so the seeded centres keep no limits.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LimitTests(ApiFixture fixture)
{
    private const string Centres = "/api/platform/centres";

    private sealed record Item(int Id);

    private async Task<BrowserSession> AdminAsync()
    {
        var browser = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync("admin@platform.test", TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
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

    /// <summary>A refusal: 409 with the code and the Arabic sentence the client shows as-is.</summary>
    private static async Task<string> RefusalAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.Conflict, $"Expected 409, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            Assert.Equal("limit_reached", json.RootElement.GetProperty("code").GetString());
            return json.RootElement.GetProperty("message").GetString()!;
        }
    }

    /// <summary>A new centre with a manager signed in on its own host, and one grade to add students to.</summary>
    private async Task<(CentreDetail Centre, BrowserSession Manager, int GradeId)> NewCentreAsync(BrowserSession admin)
    {
        var slug = "l" + Guid.NewGuid().ToString("N")[..12];
        var centre = await ReadAsync<CentreDetail>(
            await admin.PostAsync(Centres, new { slug, name = "Centre " + slug, hostName = slug + ".test", planId = Plan.BasicId }),
            HttpStatusCode.Created);
        var email = $"manager@{slug}.test";
        await ReadAsync<ManagerView>(
            await admin.PostAsync($"{Centres}/{centre.Id}/managers", new { fullName = "Limits Manager", email, password = TestUsers.Password }),
            HttpStatusCode.Created);

        await fixture.KeepPasswordsAsync(slug + ".test");
        var manager = new BrowserSession(fixture.Factory, slug + ".test");
        using (var login = await manager.LoginAsync(email, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var grade = await ReadAsync<Item>(await manager.PostAsync("/api/grades", new { name = "Grade 1", sortOrder = 1 }), HttpStatusCode.Created);
        return (centre, manager, grade.Id);
    }

    private static Task<HttpResponseMessage> SetAsync(BrowserSession admin, int centreId, params object[] limits) =>
        admin.SendAsync(HttpMethod.Put, $"{Centres}/{centreId}/limits", new { limits });

    private static Task<HttpResponseMessage> AddStudentAsync(BrowserSession manager, int gradeId, string name) =>
        manager.PostAsync("/api/students", new { fullName = name, gradeId });

    private static async Task<LimitState> LimitAsync(BrowserSession browser, string path, string key) =>
        (await ReadAsync<List<LimitState>>(await browser.GetAsync(path))).Single(l => l.Key == key);

    // The brief's first check: 5 allowed with 3 there, then three more: two pass and the third is refused.
    [Fact]
    public async Task Students_stop_at_the_limit_with_an_arabic_message()
    {
        using var admin = await AdminAsync();
        var (centre, manager, gradeId) = await NewCentreAsync(admin);
        using var _ = manager;
        for (var i = 1; i <= 3; i++)
        {
            await ReadAsync<StudentView>(await AddStudentAsync(manager, gradeId, $"Student {i}"), HttpStatusCode.Created);
        }

        var saved = await ReadAsync<List<LimitState>>(
            await SetAsync(admin, centre.Id, new { key = LimitKeys.Students, value = 5, isUnlimited = false }));
        Assert.Equal((3, 5, false), saved.Where(l => l.Key == LimitKeys.Students).Select(l => (l.Usage, l.Value!.Value, l.IsUnlimited)).Single());

        await ReadAsync<StudentView>(await AddStudentAsync(manager, gradeId, "Student 4"), HttpStatusCode.Created);
        await ReadAsync<StudentView>(await AddStudentAsync(manager, gradeId, "Student 5"), HttpStatusCode.Created);
        var message = await RefusalAsync(await AddStudentAsync(manager, gradeId, "Student 6"));
        Assert.Equal("وصلت للحد المسموح: ٥ طالب.", message);

        // Nothing was added by the refused request; the centre sees the same numbers, read-only.
        var own = await LimitAsync(manager, "/api/limits", LimitKeys.Students);
        Assert.Equal((5, 5), (own.Usage, own.Value!.Value));

        // Archiving frees a place; editing is never limited.
        var list = await ReadAsync<PagedResult<StudentListItem>>(await manager.GetAsync("/api/students?pageSize=50"));
        Assert.Equal(5, list.Total);
        var first = list.Items[0];
        using (var archive = await manager.PostAsync($"/api/students/{first.Id}/archive"))
        {
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        }

        await ReadAsync<StudentView>(await AddStudentAsync(manager, gradeId, "Student 6"), HttpStatusCode.Created);
    }

    [Fact]
    public async Task Unlimited_means_no_check()
    {
        using var admin = await AdminAsync();
        var (centre, manager, _) = await NewCentreAsync(admin);
        using var __ = manager;

        await ReadAsync<List<LimitState>>(await SetAsync(admin, centre.Id, new { key = LimitKeys.Teachers, value = 1, isUnlimited = false }));
        await ReadAsync<TeacherView>(await manager.PostAsync("/api/teachers", new { fullName = "Teacher 1" }), HttpStatusCode.Created);
        Assert.Equal("وصلت للحد المسموح: ١ مدرس.", await RefusalAsync(await manager.PostAsync("/api/teachers", new { fullName = "Teacher 2" })));

        await ReadAsync<List<LimitState>>(await SetAsync(admin, centre.Id, new { key = LimitKeys.Teachers, value = (int?)null, isUnlimited = true }));
        for (var i = 2; i <= 4; i++)
        {
            await ReadAsync<TeacherView>(await manager.PostAsync("/api/teachers", new { fullName = $"Teacher {i}" }), HttpStatusCode.Created);
        }

        var teachers = await LimitAsync(manager, "/api/limits", LimitKeys.Teachers);
        Assert.Equal((4, (int?)null, true), (teachers.Usage, teachers.Value, teachers.IsUnlimited));
    }

    [Fact]
    public async Task Lowering_below_usage_is_allowed_deletes_nothing_and_is_audited()
    {
        using var admin = await AdminAsync();
        var (centre, manager, gradeId) = await NewCentreAsync(admin);
        using var _ = manager;
        for (var i = 1; i <= 3; i++)
        {
            await ReadAsync<StudentView>(await AddStudentAsync(manager, gradeId, $"Student {i}"), HttpStatusCode.Created);
        }

        await ReadAsync<List<LimitState>>(await SetAsync(admin, centre.Id, new { key = LimitKeys.Students, value = 10, isUnlimited = false }));
        var lowered = await ReadAsync<List<LimitState>>(await SetAsync(admin, centre.Id, new { key = LimitKeys.Students, value = 2, isUnlimited = false }));
        var students = lowered.Single(l => l.Key == LimitKeys.Students);
        Assert.Equal((3, 2), (students.Usage, students.Value!.Value));

        var list = await ReadAsync<PagedResult<StudentListItem>>(await manager.GetAsync("/api/students?pageSize=50"));
        Assert.Equal(3, list.Total);
        await RefusalAsync(await AddStudentAsync(manager, gradeId, "Student 4"));

        // Editing an existing student still works over the limit.
        var edited = list.Items[0];
        using (var edit = await manager.SendAsync(HttpMethod.Put, $"/api/students/{edited.Id}", new { fullName = edited.FullName + " Edited", gradeId }))
        {
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        }

        // The trail keeps the old and new value of each change, newest first, as done by the platform.
        var trail = await ReadAsync<PagedResult<AuditItem>>(await admin.GetAsync($"{Centres}/{centre.Id}/audit?area=platform"));
        var entries = trail.Items.Where(i => i.Action == AuditActions.LimitSet).ToList();
        Assert.Equal(2, entries.Count);
        Assert.All(entries, e => Assert.Equal(LimitKeys.Students, e.EntityRef));
        using (var latest = JsonDocument.Parse(entries[0].Details!))
        {
            Assert.Equal("10", latest.RootElement.GetProperty("old").GetString());
            Assert.Equal("2", latest.RootElement.GetProperty("new").GetString());
        }

        using (var first = JsonDocument.Parse(entries[1].Details!))
        {
            Assert.Equal("unlimited", first.RootElement.GetProperty("old").GetString());
            Assert.Equal("10", first.RootElement.GetProperty("new").GetString());
        }
    }

    [Fact]
    public async Task Bulk_generation_is_refused_as_a_whole()
    {
        using var admin = await AdminAsync();
        var (centre, manager, gradeId) = await NewCentreAsync(admin);
        using var _ = manager;
        var subject = await ReadAsync<Item>(await manager.PostAsync("/api/subjects", new { name = "Maths" }), HttpStatusCode.Created);
        var teacher = await ReadAsync<TeacherView>(await manager.PostAsync("/api/teachers", new { fullName = "Teacher" }), HttpStatusCode.Created);
        var group = await ReadAsync<GroupView>(
            await manager.PostAsync("/api/groups", new
            {
                name = "Group",
                subjectId = subject.Id,
                gradeId,
                teacherId = teacher.Id,
                monthlyFeePiasters = 10000,
                schedules = new[] { new { day = 6, startTime = "16:00:00", endTime = "18:00:00" } },
            }),
            HttpStatusCode.Created);
        for (var i = 1; i <= 3; i++)
        {
            var student = await ReadAsync<StudentView>(await AddStudentAsync(manager, gradeId, $"Student {i}"), HttpStatusCode.Created);
            await ReadAsync<EnrollmentView>(
                await manager.PostAsync($"/api/groups/{group.Id}/enrollments", new { studentId = student.Id, enrolledOn = "2026-11-01" }),
                HttpStatusCode.Created);
        }

        await ReadAsync<List<LimitState>>(await SetAsync(admin, centre.Id, new { key = LimitKeys.Charges, value = 2, isUnlimited = false }));
        var message = await RefusalAsync(await manager.PostAsync("/api/charges/generate?month=2026-11"));
        Assert.StartsWith("وصلت للحد المسموح: ٢ اشتراك شهري.", message, StringComparison.Ordinal);
        Assert.Contains("فلم يُضف شيء", message, StringComparison.Ordinal);

        var charges = await ReadAsync<PagedResult<ChargeView>>(await manager.GetAsync("/api/charges?month=2026-11&pageSize=50"));
        Assert.Equal(0, charges.Total);

        // With room for all three, all three are made.
        await ReadAsync<List<LimitState>>(await SetAsync(admin, centre.Id, new { key = LimitKeys.Charges, value = 3, isUnlimited = false }));
        Assert.Equal(3, (await ReadAsync<GenerateResult>(await manager.PostAsync("/api/charges/generate?month=2026-11"))).Created);
    }

    [Fact]
    public async Task A_centre_cannot_reach_the_limits_editor()
    {
        using var admin = await AdminAsync();
        var (centre, manager, _) = await NewCentreAsync(admin);
        using var __ = manager;

        // The platform API does not exist on centre hosts, and the centre's own API is read-only.
        using (var platform = await manager.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/limits",
            new { limits = new[] { new { key = LimitKeys.Students, value = 1000, isUnlimited = false } } }))
        {
            Assert.Equal(HttpStatusCode.NotFound, platform.StatusCode);
        }

        using (var own = await manager.SendAsync(HttpMethod.Put, "/api/limits",
            new { limits = new[] { new { key = LimitKeys.Students, value = 1000, isUnlimited = false } } }))
        {
            Assert.Contains(own.StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
        }

        // Employees do not see the limits page at all.
        using var employee = new BrowserSession(fixture.Factory, "alnoor.test");
        using (var login = await employee.LoginAsync("01000000002", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using (var read = await employee.GetAsync("/api/limits"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        }
    }

    [Fact]
    public async Task Invalid_input_is_refused_by_field()
    {
        using var admin = await AdminAsync();
        var (centre, manager, _) = await NewCentreAsync(admin);
        using var __ = manager;

        using var response = await SetAsync(admin, centre.Id,
            new { key = LimitKeys.Students, value = (int?)null, isUnlimited = false },
            new { key = LimitKeys.Teachers, value = -1, isUnlimited = false },
            new { key = "nope", value = 1, isUnlimited = false });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var errors = json.RootElement.GetProperty("errors");
        Assert.Equal("required", errors.GetProperty(LimitKeys.Students)[0].GetString());
        Assert.Equal("out_of_range", errors.GetProperty(LimitKeys.Teachers)[0].GetString());
        Assert.Equal("out_of_range", errors.GetProperty("limits")[0].GetString());
    }
}
