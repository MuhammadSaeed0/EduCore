using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Persistence;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Isolation;

/// <summary>
/// Scenario 1 (a centre cannot read another centre's data) and the modification half of
/// scenario 2 (a centre cannot change another centre's data), through the public API.
/// Alnoor's manager is signed in on Alnoor's domain; Mostakbal is the other centre.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class TenantIsolationApiTests(ApiFixture fixture)
{
    private CentreData Other => fixture.Mostakbal;

    private CentreData Own => fixture.Alnoor;

    private async Task<BrowserSession> AlnoorManagerAsync()
    {
        var browser = new BrowserSession(fixture.Factory, "alnoor.test");
        using var response = await browser.LoginAsync("manager@alnoor.test", TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private static async Task<string[]> ErrorCodesAsync(HttpResponseMessage response, string field)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
            ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
            : [];
    }

    private static object StudentBody(int gradeId, string name = "Changed Name") =>
        new { fullName = name, gradeId, phone = (string?)null };

    // ---- Reading -----------------------------------------------------------------------------

    [Theory]
    [InlineData("/api/students/{student}")]
    [InlineData("/api/teachers/{teacher}")]
    [InlineData("/api/groups/{group}")]
    [InlineData("/api/groups/{group}/enrollments")]
    public async Task Other_centres_rows_are_not_found_by_id(string template)
    {
        using var browser = await AlnoorManagerAsync();
        var path = template
            .Replace("{student}", Other.StudentId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{teacher}", Other.TeacherId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{group}", Other.GroupId.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);

        using var response = await browser.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Lists_contain_only_the_centres_own_rows()
    {
        using var browser = await AlnoorManagerAsync();

        var students = await (await browser.GetAsync("/api/students?includeArchived=true&pageSize=100")).Content
            .ReadFromJsonAsync<PagedResult<StudentListItem>>();
        var teachers = await (await browser.GetAsync("/api/teachers?includeArchived=true")).Content.ReadFromJsonAsync<List<TeacherView>>();
        var groups = await (await browser.GetAsync("/api/groups?includeArchived=true")).Content.ReadFromJsonAsync<List<GroupView>>();
        var grades = await (await browser.GetAsync("/api/grades?includeArchived=true")).Content.ReadFromJsonAsync<List<GradeView>>();
        var subjects = await (await browser.GetAsync("/api/subjects?includeArchived=true")).Content.ReadFromJsonAsync<List<SubjectView>>();

        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        Assert.Equal((await db.Students.Select(s => s.Id).ToListAsync()).ToHashSet(), students!.Items.Select(s => s.Id).ToHashSet());
        Assert.Equal((await db.Teachers.Select(s => s.Id).ToListAsync()).ToHashSet(), teachers!.Select(s => s.Id).ToHashSet());
        Assert.Equal((await db.Groups.Select(s => s.Id).ToListAsync()).ToHashSet(), groups!.Select(s => s.Id).ToHashSet());
        Assert.Equal((await db.Grades.Select(s => s.Id).ToListAsync()).ToHashSet(), grades!.Select(s => s.Id).ToHashSet());
        Assert.Equal((await db.Subjects.Select(s => s.Id).ToListAsync()).ToHashSet(), subjects!.Select(s => s.Id).ToHashSet());

        Assert.DoesNotContain(Other.StudentId, students.Items.Select(s => s.Id));
        Assert.DoesNotContain(Other.TeacherId, teachers!.Select(s => s.Id));
        Assert.DoesNotContain(Other.GroupId, groups!.Select(s => s.Id));
        Assert.DoesNotContain(Other.GradeId, grades!.Select(s => s.Id));
    }

    [Fact]
    public async Task Search_does_not_reach_other_centres()
    {
        using var browser = await AlnoorManagerAsync();

        var byName = await (await browser.GetAsync("/api/students?search=Mostakbal")).Content.ReadFromJsonAsync<PagedResult<StudentListItem>>();
        var byPhone = await (await browser.GetAsync("/api/students?search=01200000001")).Content.ReadFromJsonAsync<PagedResult<StudentListItem>>();

        Assert.Empty(byName!.Items);
        Assert.All(byPhone!.Items, s => Assert.NotEqual(Other.StudentId, s.Id));
    }

    [Fact]
    public async Task Filtering_by_another_centres_group_returns_nothing()
    {
        using var browser = await AlnoorManagerAsync();
        var result = await (await browser.GetAsync($"/api/students?groupId={Other.GroupId}")).Content.ReadFromJsonAsync<PagedResult<StudentListItem>>();
        Assert.Equal(0, result!.Total);
    }

    // ---- Changing ----------------------------------------------------------------------------

    [Fact]
    public async Task Other_centres_student_cannot_be_updated_or_archived()
    {
        using var browser = await AlnoorManagerAsync();

        using var update = await browser.SendAsync(HttpMethod.Put, $"/api/students/{Other.StudentId}", StudentBody(Own.GradeId));
        using var archive = await browser.PostAsync($"/api/students/{Other.StudentId}/archive");

        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, archive.StatusCode);

        await using var db = fixture.CreateDbContext(fixture.Centres.Mostakbal);
        var student = await db.Students.SingleAsync(s => s.Id == Other.StudentId);
        Assert.Equal("Mostakbal Student", student.FullName);
        Assert.True(student.IsActive);
    }

    [Fact]
    public async Task Other_centres_teacher_group_and_catalog_cannot_be_changed()
    {
        using var browser = await AlnoorManagerAsync();

        using var teacher = await browser.SendAsync(HttpMethod.Put, $"/api/teachers/{Other.TeacherId}", new { fullName = "Hijacked" });
        using var teacherArchive = await browser.PostAsync($"/api/teachers/{Other.TeacherId}/archive");
        using var group = await browser.SendAsync(HttpMethod.Put, $"/api/groups/{Other.GroupId}", new
        {
            name = "Hijacked", subjectId = Own.SubjectId, gradeId = Own.GradeId, teacherId = Own.TeacherId, monthlyFeePiasters = 1,
        });
        using var groupArchive = await browser.PostAsync($"/api/groups/{Other.GroupId}/archive");
        using var grade = await browser.SendAsync(HttpMethod.Put, $"/api/grades/{Other.GradeId}", new { name = "Hijacked", sortOrder = 1 });
        using var subject = await browser.PostAsync($"/api/subjects/{Other.SubjectId}/archive");

        Assert.All([teacher, teacherArchive, group, groupArchive, grade, subject], r => Assert.Equal(HttpStatusCode.NotFound, r.StatusCode));

        await using var db = fixture.CreateDbContext(fixture.Centres.Mostakbal);
        Assert.Equal("Mostakbal Teacher", (await db.Teachers.SingleAsync(t => t.Id == Other.TeacherId)).FullName);
        var otherGroup = await db.Groups.SingleAsync(g => g.Id == Other.GroupId);
        Assert.Equal("Mostakbal Group", otherGroup.Name);
        Assert.True(otherGroup.IsActive);
        Assert.NotEqual("Hijacked", (await db.Grades.SingleAsync(g => g.Id == Other.GradeId)).Name);
        Assert.True((await db.Subjects.SingleAsync(s => s.Id == Other.SubjectId)).IsActive);
    }

    [Fact]
    public async Task Other_centres_enrollment_cannot_be_ended()
    {
        using var browser = await AlnoorManagerAsync();

        using var viaOtherGroup = await browser.PostAsync($"/api/groups/{Other.GroupId}/enrollments/{Other.EnrollmentId}/end");
        using var viaOwnGroup = await browser.PostAsync($"/api/groups/{Own.GroupId}/enrollments/{Other.EnrollmentId}/end");

        Assert.Equal(HttpStatusCode.NotFound, viaOtherGroup.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, viaOwnGroup.StatusCode);

        await using var db = fixture.CreateDbContext(fixture.Centres.Mostakbal);
        Assert.Null((await db.Enrollments.SingleAsync(e => e.Id == Other.EnrollmentId)).LeftOn);
    }

    // ---- Linking to another centre's rows ------------------------------------------------------

    [Fact]
    public async Task Group_cannot_reference_another_centres_teacher_subject_or_grade()
    {
        using var browser = await AlnoorManagerAsync();

        using var response = await browser.PostAsync("/api/groups", new
        {
            name = "Cross-centre group",
            subjectId = Other.SubjectId,
            gradeId = Other.GradeId,
            teacherId = Other.TeacherId,
            monthlyFeePiasters = 10000,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("not_found", await ErrorCodesAsync(response, "teacherId"));
        Assert.Contains("not_found", await ErrorCodesAsync(response, "subjectId"));
        Assert.Contains("not_found", await ErrorCodesAsync(response, "gradeId"));
    }

    [Fact]
    public async Task Student_cannot_use_another_centres_grade()
    {
        using var browser = await AlnoorManagerAsync();

        using var create = await browser.PostAsync("/api/students", StudentBody(Other.GradeId, "Cross-centre student"));
        using var update = await browser.SendAsync(HttpMethod.Put, $"/api/students/{Own.StudentId}", StudentBody(Other.GradeId, "Alnoor Student"));

        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.Contains("not_found", await ErrorCodesAsync(create, "gradeId"));
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
    }

    [Fact]
    public async Task Another_centres_student_cannot_be_enrolled_and_another_centres_group_cannot_be_joined()
    {
        using var browser = await AlnoorManagerAsync();

        using var otherStudent = await browser.PostAsync($"/api/groups/{Own.GroupId}/enrollments", new { studentId = Other.StudentId });
        using var otherGroup = await browser.PostAsync($"/api/groups/{Other.GroupId}/enrollments", new { studentId = Own.StudentId });

        Assert.Equal(HttpStatusCode.BadRequest, otherStudent.StatusCode);
        Assert.Contains("not_found", await ErrorCodesAsync(otherStudent, "studentId"));
        Assert.Equal(HttpStatusCode.NotFound, otherGroup.StatusCode);

        await using var db = fixture.CreateDbContext(fixture.Centres.Mostakbal);
        Assert.Equal(1, await db.Enrollments.CountAsync(e => e.StudentId == Other.StudentId));
    }

    [Fact]
    public async Task Centre_id_in_the_request_body_is_ignored()
    {
        using var browser = await AlnoorManagerAsync();

        using var response = await browser.PostAsync("/api/students", new
        {
            fullName = "Body Centre Student",
            gradeId = Own.GradeId,
            centreId = fixture.Centres.Mostakbal.Id,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<StudentView>();

        await using var db = fixture.CreateDbContext();
        var centreId = await db.Students.IgnoreQueryFilters([EduCoreDbContext.TenantFilter])
            .Where(s => s.Id == created!.Id)
            .Select(s => s.CentreId)
            .SingleAsync();
        Assert.Equal(fixture.Centres.Alnoor.Id, centreId);
    }
}
