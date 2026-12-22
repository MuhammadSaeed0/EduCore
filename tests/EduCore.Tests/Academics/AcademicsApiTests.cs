using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Academics;

[Collection(ApiCollection.Name)]
public sealed class AcademicsApiTests(ApiFixture fixture)
{
    private CentreData Own => fixture.Alnoor;

    private async Task<BrowserSession> SignInAsync(string login)
    {
        var browser = new BrowserSession(fixture.Factory, "alnoor.test");
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private Task<BrowserSession> ManagerAsync() => SignInAsync("manager@alnoor.test");

    private Task<BrowserSession> EmployeeAsync() => SignInAsync("01000000002");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        var value = await response.Content.ReadFromJsonAsync<T>();
        Assert.NotNull(value);
        return value;
    }

    private static async Task<string[]> ErrorCodesAsync(HttpResponseMessage response, string field)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
            ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
            : [];
    }

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..Math.Min(prefix.Length + 9, 60)];

    // ---- Scenario 4: what an employee may and may not do ---------------------------------------

    [Fact]
    public async Task Employee_reads_everything_and_manages_students_and_enrollments()
    {
        using var browser = await EmployeeAsync();

        foreach (var path in new[] { "/api/students", "/api/teachers", "/api/groups", "/api/grades", "/api/subjects", $"/api/groups/{Own.GroupId}/enrollments" })
        {
            using var read = await browser.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        }

        var student = await ReadAsync<StudentView>(
            await browser.PostAsync("/api/students", new { fullName = Unique("Employee Student"), gradeId = Own.GradeId }),
            HttpStatusCode.Created);
        await ReadAsync<StudentView>(
            await browser.SendAsync(HttpMethod.Put, $"/api/students/{student.Id}", new { fullName = "Edited By Employee", gradeId = Own.GradeId }),
            HttpStatusCode.OK);
        var enrollment = await ReadAsync<EnrollmentView>(
            await browser.PostAsync($"/api/groups/{Own.GroupId}/enrollments", new { studentId = student.Id }),
            HttpStatusCode.Created);
        await ReadAsync<EnrollmentView>(
            await browser.PostAsync($"/api/groups/{Own.GroupId}/enrollments/{enrollment.Id}/end"),
            HttpStatusCode.OK);
    }

    [Fact]
    public async Task Employee_cannot_do_manager_only_actions()
    {
        using var browser = await EmployeeAsync();

        var attempts = new List<HttpResponseMessage>
        {
            await browser.PostAsync($"/api/students/{Own.StudentId}/archive"),
            await browser.PostAsync($"/api/students/{Own.StudentId}/restore"),
            await browser.PostAsync("/api/teachers", new { fullName = "Not Allowed" }),
            await browser.SendAsync(HttpMethod.Put, $"/api/teachers/{Own.TeacherId}", new { fullName = "Not Allowed" }),
            await browser.PostAsync($"/api/teachers/{Own.TeacherId}/archive"),
            await browser.PostAsync("/api/groups", new { name = "Not Allowed", subjectId = Own.SubjectId, gradeId = Own.GradeId, teacherId = Own.TeacherId }),
            await browser.PostAsync($"/api/groups/{Own.GroupId}/archive"),
            await browser.PostAsync("/api/grades", new { name = "Not Allowed", sortOrder = 1 }),
            await browser.PostAsync("/api/subjects", new { name = "Not Allowed" }),
            await browser.PostAsync($"/api/subjects/{Own.SubjectId}/archive"),
        };

        Assert.All(attempts, r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
        attempts.ForEach(r => r.Dispose());

        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        Assert.True((await db.Students.SingleAsync(s => s.Id == Own.StudentId)).IsActive);
        Assert.Equal("Alnoor Teacher", (await db.Teachers.SingleAsync(t => t.Id == Own.TeacherId)).FullName);
        Assert.False(await db.Teachers.AnyAsync(t => t.FullName == "Not Allowed"));
    }

    [Theory]
    [InlineData("/api/students")]
    [InlineData("/api/teachers")]
    [InlineData("/api/groups")]
    [InlineData("/api/grades")]
    [InlineData("/api/subjects")]
    public async Task Anonymous_users_get_nothing(string path)
    {
        using var browser = new BrowserSession(fixture.Factory, "alnoor.test");
        using var response = await browser.GetAsync(path);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Writes_without_the_antiforgery_header_are_rejected()
    {
        using var browser = await ManagerAsync();
        browser.SendXsrfHeader = false;

        using var response = await browser.PostAsync("/api/teachers", new { fullName = "No Token Teacher" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        Assert.False(await db.Teachers.AnyAsync(t => t.FullName == "No Token Teacher"));
    }

    // ---- A manager's full flow -----------------------------------------------------------------

    [Fact]
    public async Task Manager_sets_up_a_group_and_enrolls_a_student()
    {
        using var browser = await ManagerAsync();

        var teacher = await ReadAsync<TeacherView>(
            await browser.PostAsync("/api/teachers", new { fullName = "  New   Teacher  ", phone = "+20 111 000 0009" }),
            HttpStatusCode.Created);
        Assert.Equal("New Teacher", teacher.FullName);
        Assert.Equal("01110000009", teacher.Phone);

        var group = await ReadAsync<GroupView>(
            await browser.PostAsync("/api/groups", new
            {
                name = Unique("Flow Group"),
                subjectId = Own.SubjectId,
                gradeId = Own.GradeId,
                teacherId = teacher.Id,
                monthlyFeePiasters = 27550,
                schedules = new[]
                {
                    new { day = 6, startTime = "16:00:00", endTime = "18:00:00" },
                    new { day = 1, startTime = "17:00:00", endTime = "19:00:00" },
                },
            }),
            HttpStatusCode.Created);
        Assert.Equal(27550, group.MonthlyFeePiasters);
        Assert.Equal(teacher.FullName, group.TeacherName);
        Assert.Equal([DayOfWeek.Monday, DayOfWeek.Saturday], group.Schedules.Select(s => s.Day));

        var student = await ReadAsync<StudentView>(
            await browser.PostAsync("/api/students", new
            {
                fullName = Unique("Flow Student"),
                gradeId = Own.GradeId,
                phone = "٠١٢٣٤٥٦٧٨٩٠",
                guardianName = "Guardian",
                guardianPhone = "0020 155 000 0001",
                guardianRelation = "Father",
            }),
            HttpStatusCode.Created);
        Assert.Equal("01234567890", student.Phone);
        Assert.Equal("01550000001", student.GuardianPhone);

        var enrollment = await ReadAsync<EnrollmentView>(
            await browser.PostAsync($"/api/groups/{group.Id}/enrollments", new { studentId = student.Id, enrolledOn = "2026-10-01" }),
            HttpStatusCode.Created);

        using var duplicate = await browser.PostAsync($"/api/groups/{group.Id}/enrollments", new { studentId = student.Id });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains("already_enrolled", await ErrorCodesAsync(duplicate, "studentId"));

        var groupNow = await ReadAsync<GroupView>(await browser.GetAsync($"/api/groups/{group.Id}"), HttpStatusCode.OK);
        Assert.Equal(1, groupNow.ActiveStudents);

        using var tooEarly = await browser.PostAsync($"/api/groups/{group.Id}/enrollments/{enrollment.Id}/end", new { leftOn = "2026-09-01" });
        Assert.Equal(HttpStatusCode.BadRequest, tooEarly.StatusCode);

        var ended = await ReadAsync<EnrollmentView>(
            await browser.PostAsync($"/api/groups/{group.Id}/enrollments/{enrollment.Id}/end", new { leftOn = "2026-11-30" }),
            HttpStatusCode.OK);
        Assert.Equal(new DateOnly(2026, 11, 30), ended.LeftOn);

        using var endedTwice = await browser.PostAsync($"/api/groups/{group.Id}/enrollments/{enrollment.Id}/end");
        Assert.Equal(HttpStatusCode.Conflict, endedTwice.StatusCode);

        // After leaving, the student can join the same group again; history is kept.
        await ReadAsync<EnrollmentView>(
            await browser.PostAsync($"/api/groups/{group.Id}/enrollments", new { studentId = student.Id }),
            HttpStatusCode.Created);
        var history = await ReadAsync<StudentView>(await browser.GetAsync($"/api/students/{student.Id}"), HttpStatusCode.OK);
        Assert.Equal(2, history.Enrollments.Count);
    }

    // ---- Validation ----------------------------------------------------------------------------

    [Fact]
    public async Task Student_input_is_validated()
    {
        using var browser = await ManagerAsync();

        using var response = await browser.PostAsync("/api/students", new
        {
            fullName = "   ",
            gradeId = 0,
            phone = "12ab",
            notes = new string('x', 1001),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("required", await ErrorCodesAsync(response, "fullName"));
        Assert.Contains("not_found", await ErrorCodesAsync(response, "gradeId"));
        Assert.Contains("invalid_phone", await ErrorCodesAsync(response, "phone"));
        Assert.Contains("too_long", await ErrorCodesAsync(response, "notes"));
    }

    [Fact]
    public async Task Group_input_is_validated()
    {
        using var browser = await ManagerAsync();

        using var response = await browser.PostAsync("/api/groups", new
        {
            name = "Bad Group",
            subjectId = Own.SubjectId,
            gradeId = Own.GradeId,
            teacherId = Own.TeacherId,
            monthlyFeePiasters = -1,
            schedules = new[] { new { day = 2, startTime = "18:00:00", endTime = "17:00:00" } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("out_of_range", await ErrorCodesAsync(response, "monthlyFee"));
        Assert.Contains("invalid_times", await ErrorCodesAsync(response, "schedules"));
    }

    [Fact]
    public async Task Archived_rows_cannot_be_newly_used()
    {
        using var browser = await ManagerAsync();

        var teacher = await ReadAsync<TeacherView>(await browser.PostAsync("/api/teachers", new { fullName = "Leaving Teacher" }), HttpStatusCode.Created);
        await ReadAsync<TeacherView>(await browser.PostAsync($"/api/teachers/{teacher.Id}/archive"), HttpStatusCode.OK);

        using var group = await browser.PostAsync("/api/groups", new
        {
            name = "With Archived Teacher", subjectId = Own.SubjectId, gradeId = Own.GradeId, teacherId = teacher.Id, monthlyFeePiasters = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, group.StatusCode);
        Assert.Contains("archived", await ErrorCodesAsync(group, "teacherId"));

        var student = await ReadAsync<StudentView>(
            await browser.PostAsync("/api/students", new { fullName = Unique("Archived Student"), gradeId = Own.GradeId }), HttpStatusCode.Created);
        await ReadAsync<StudentView>(await browser.PostAsync($"/api/students/{student.Id}/archive"), HttpStatusCode.OK);

        using var enroll = await browser.PostAsync($"/api/groups/{Own.GroupId}/enrollments", new { studentId = student.Id });
        Assert.Equal(HttpStatusCode.BadRequest, enroll.StatusCode);
        Assert.Contains("archived", await ErrorCodesAsync(enroll, "studentId"));

        var activeList = await ReadAsync<PagedResult<StudentListItem>>(await browser.GetAsync("/api/students?pageSize=100"), HttpStatusCode.OK);
        Assert.DoesNotContain(student.Id, activeList.Items.Select(s => s.Id));
        var fullList = await ReadAsync<PagedResult<StudentListItem>>(await browser.GetAsync("/api/students?pageSize=100&includeArchived=true"), HttpStatusCode.OK);
        Assert.Contains(student.Id, fullList.Items.Select(s => s.Id));
    }

    [Fact]
    public async Task Archiving_a_student_ends_their_open_enrollments()
    {
        using var browser = await ManagerAsync();

        var student = await ReadAsync<StudentView>(
            await browser.PostAsync("/api/students", new { fullName = Unique("Leaving Student"), gradeId = Own.GradeId }), HttpStatusCode.Created);
        var current = await ReadAsync<EnrollmentView>(
            await browser.PostAsync($"/api/groups/{Own.GroupId}/enrollments", new { studentId = student.Id }), HttpStatusCode.Created);
        var today = current.EnrolledOn;

        var later = await ReadAsync<GroupView>(await browser.PostAsync("/api/groups", new
        {
            name = Unique("Later Group"), subjectId = Own.SubjectId, gradeId = Own.GradeId, teacherId = Own.TeacherId, monthlyFeePiasters = 0,
        }), HttpStatusCode.Created);
        var startsLater = today.AddDays(10);
        await ReadAsync<EnrollmentView>(
            await browser.PostAsync($"/api/groups/{later.Id}/enrollments", new { studentId = student.Id, enrolledOn = startsLater }), HttpStatusCode.Created);

        var membersBefore = (await ReadAsync<GroupView>(await browser.GetAsync($"/api/groups/{Own.GroupId}"), HttpStatusCode.OK)).ActiveStudents;

        var archived = await ReadAsync<StudentView>(await browser.PostAsync($"/api/students/{student.Id}/archive"), HttpStatusCode.OK);

        Assert.False(archived.IsActive);
        Assert.Equal(today, archived.Enrollments.Single(e => e.GroupId == Own.GroupId).LeftOn);
        Assert.Equal(startsLater, archived.Enrollments.Single(e => e.GroupId == later.Id).LeftOn);
        var membersAfter = (await ReadAsync<GroupView>(await browser.GetAsync($"/api/groups/{Own.GroupId}"), HttpStatusCode.OK)).ActiveStudents;
        Assert.Equal(membersBefore - 1, membersAfter);

        // Restoring brings the student back without re-opening old enrollments.
        var restored = await ReadAsync<StudentView>(await browser.PostAsync($"/api/students/{student.Id}/restore"), HttpStatusCode.OK);
        Assert.True(restored.IsActive);
        Assert.All(restored.Enrollments, e => Assert.NotNull(e.LeftOn));
    }

    [Fact]
    public async Task Students_are_found_by_part_of_their_or_their_guardians_phone()
    {
        using var browser = await ManagerAsync();
        var guardianPhone = "0129" + Random.Shared.Next(1_000_000, 9_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var student = await ReadAsync<StudentView>(
            await browser.PostAsync("/api/students", new { fullName = Unique("Phone Search"), gradeId = Own.GradeId, guardianPhone }), HttpStatusCode.Created);
        var part = guardianPhone[3..9];
        var arabicPart = string.Concat(part.Select(c => (char)('\u0660' + (c - '0'))));

        // Any part of the number: short, Arabic digits, spaced or dashed, or written with +20 / 0020.
        foreach (var term in new[] { part, arabicPart, guardianPhone, guardianPhone[^3..], $"{guardianPhone[..4]} {guardianPhone[4..8]}",
            $"{guardianPhone[..4]}-{guardianPhone[4..]}", "+20 " + guardianPhone[1..7], "0020" + guardianPhone[1..] })
        {
            var found = await ReadAsync<PagedResult<StudentListItem>>(
                await browser.GetAsync($"/api/students?search={Uri.EscapeDataString(term)}&pageSize=100"), HttpStatusCode.OK);
            Assert.Contains(student.Id, found.Items.Select(s => s.Id));
        }

        // Digits that are not in the number find nothing.
        var other = await ReadAsync<PagedResult<StudentListItem>>(
            await browser.GetAsync($"/api/students?search=0129-{(guardianPhone[4] == '9' ? '8' : '9')}{guardianPhone[5..]}&pageSize=100"), HttpStatusCode.OK);
        Assert.DoesNotContain(student.Id, other.Items.Select(s => s.Id));
    }

    [Theory]
    [InlineData("262", "262")]
    [InlineData("\u0660\u0661\u0661\u0662", "0112")]
    [InlineData("0112 093-9262", "01120939262")]
    [InlineData("(0112) 093.9262", "01120939262")]
    [InlineData("+20 112 09", "011209")]
    [InlineData("+2", "2")]
    [InlineData("00201120939262", "01120939262")]
    [InlineData("\u0623\u062d\u0645\u062f", null)]
    [InlineData("\u0623\u062d\u0645\u062f 0112", null)]
    [InlineData("01+12", null)]
    [InlineData(" - ", null)]
    public void A_search_is_read_as_part_of_a_phone_only_when_it_is_digits(string search, string? expected) =>
        Assert.Equal(expected, EduCore.Infrastructure.Identity.LoginIdentifier.PhoneSearchDigits(search));

    [Fact]
    public async Task Grade_and_subject_names_are_unique_within_the_centre()
    {
        using var browser = await ManagerAsync();
        var name = Unique("Grade");

        await ReadAsync<GradeView>(await browser.PostAsync("/api/grades", new { name, sortOrder = 500 }), HttpStatusCode.Created);
        using var duplicate = await browser.PostAsync("/api/grades", new { name = $"  {name.ToUpperInvariant()} ", sortOrder = 501 });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains("duplicate", await ErrorCodesAsync(duplicate, "name"));

        // Names are unique per centre only: both centres start with the same default subjects.
        await using var other = fixture.CreateDbContext(fixture.Centres.Mostakbal);
        await using var own = fixture.CreateDbContext(fixture.Centres.Alnoor);
        Assert.True(await other.Subjects.AnyAsync(s => s.Name == CentreCatalogDefaults.Subjects[0]));
        Assert.True(await own.Subjects.AnyAsync(s => s.Name == CentreCatalogDefaults.Subjects[0]));
    }

    [Fact]
    public async Task New_centres_get_the_default_grades_and_subjects()
    {
        using var browser = await ManagerAsync();
        var grades = await ReadAsync<List<GradeView>>(await browser.GetAsync("/api/grades"), HttpStatusCode.OK);
        var subjects = await ReadAsync<List<SubjectView>>(await browser.GetAsync("/api/subjects"), HttpStatusCode.OK);

        Assert.Equal(CentreCatalogDefaults.Grades.Count, grades.Count(g => CentreCatalogDefaults.Grades.Contains(g.Name)));
        Assert.Equal(CentreCatalogDefaults.Subjects.Count, subjects.Count(s => CentreCatalogDefaults.Subjects.Contains(s.Name)));
        Assert.Equal(CentreCatalogDefaults.Grades[0], grades.OrderBy(g => g.SortOrder).First().Name);
    }

    // ---- Search and paging ---------------------------------------------------------------------

    [Fact]
    public async Task Students_can_be_searched_by_name_or_phone_and_paged()
    {
        using var browser = await ManagerAsync();
        // Starts with a letter so the tag is never read as a phone number.
        var tag = "q" + Guid.NewGuid().ToString("N")[..7];
        var digits = Random.Shared.Next(1_000_000, 9_999_999);
        for (var i = 1; i <= 3; i++)
        {
            await ReadAsync<StudentView>(
                await browser.PostAsync("/api/students", new { fullName = $"Search {tag} {i}", gradeId = Own.GradeId, phone = $"010{digits}{i}" }),
                HttpStatusCode.Created);
        }

        var byTaggedPhone = await ReadAsync<PagedResult<StudentListItem>>(await browser.GetAsync($"/api/students?search=010{digits}2"), HttpStatusCode.OK);
        Assert.Single(byTaggedPhone.Items);

        var page1 = await ReadAsync<PagedResult<StudentListItem>>(await browser.GetAsync($"/api/students?search={tag}&pageSize=2"), HttpStatusCode.OK);
        var page2 = await ReadAsync<PagedResult<StudentListItem>>(await browser.GetAsync($"/api/students?search={tag}&pageSize=2&page=2"), HttpStatusCode.OK);
        Assert.Equal(3, page1.Total);
        Assert.Equal(2, page1.Items.Count);
        Assert.Single(page2.Items);

        using var hugePage = await browser.GetAsync($"/api/students?search={tag}&page=2147483647");
        Assert.Equal(HttpStatusCode.OK, hugePage.StatusCode);

        var wildcard = await ReadAsync<PagedResult<StudentListItem>>(await browser.GetAsync("/api/students?search=%25"), HttpStatusCode.OK);
        Assert.Equal(0, wildcard.Total);

        var byPhone = await ReadAsync<PagedResult<StudentListItem>>(await browser.GetAsync("/api/students?search=01200000001"), HttpStatusCode.OK);
        Assert.Contains(Own.StudentId, byPhone.Items.Select(s => s.Id));
    }
}
