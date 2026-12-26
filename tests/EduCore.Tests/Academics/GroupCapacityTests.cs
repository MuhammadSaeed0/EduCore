using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Academics;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Academics;

/// <summary>
/// The seats of a group and its waiting list: the last seat is given once however many ask for it,
/// and whoever is waiting keeps their place until they are enrolled, archived or taken off by hand.
/// Each test creates its own centre; its group starts with one student.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class GroupCapacityTests(ApiFixture fixture)
{
    private sealed record GroupRow(int Id, string Name, int? Capacity, int ActiveStudents, int Waiting);

    private sealed record Entry(int Id, int StudentId, string StudentName, string? Note, DateTime CreatedAtUtc, string CreatedByName, string? Phone, string Text);

    private sealed record EnrollmentRow(int Id, int StudentId);

    private sealed record Centre(EduCore.Domain.Centres.Centre Entity, string Host, CentreData Data, BrowserSession Manager, BrowserSession Employee) : IDisposable
    {
        public int Group => Data.GroupId;

        public void Dispose()
        {
            Manager.Dispose();
            Employee.Dispose();
        }
    }

    // ---- Seats ----------------------------------------------------------------------------------

    [Fact]
    public async Task A_group_has_no_limit_until_it_is_given_one()
    {
        using var centre = await CentreAsync();
        var students = await StudentsAsync(centre, 2);

        Assert.Null((await GroupAsync(centre)).Capacity);
        await EnrollOkAsync(centre, students[0]);
        var group = await SetCapacityAsync(centre, 2);
        Assert.Equal((2, 2, 0), (group.Capacity, group.ActiveStudents, group.Waiting));

        Assert.Equal(["group_full"], await ErrorsAsync(await EnrollAsync(centre, students[1]), "groupId", HttpStatusCode.Conflict));
        await SetCapacityAsync(centre, null);
        await EnrollOkAsync(centre, students[1]);
        Assert.Equal(3, (await GroupAsync(centre)).ActiveStudents);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1001)]
    public async Task The_limit_is_a_sensible_number(int capacity)
    {
        using var centre = await CentreAsync();

        Assert.Equal(["out_of_range"], await ErrorsAsync(await SaveCapacityAsync(centre, capacity), "capacity"));
        Assert.Null((await GroupAsync(centre)).Capacity);
    }

    [Fact]
    public async Task A_limit_below_the_students_already_there_removes_nobody()
    {
        using var centre = await CentreAsync();
        var students = await StudentsAsync(centre, 3);
        await EnrollOkAsync(centre, students[0]);
        await EnrollOkAsync(centre, students[1]);

        var group = await SetCapacityAsync(centre, 1);

        Assert.Equal((1, 3), (group.Capacity, group.ActiveStudents));
        Assert.Equal(["group_full"], await ErrorsAsync(await EnrollAsync(centre, students[2]), "groupId", HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Someone_already_in_a_full_group_is_told_so()
    {
        using var centre = await CentreAsync();
        await SetCapacityAsync(centre, 1);

        Assert.Equal(["already_enrolled"], await ErrorsAsync(await EnrollAsync(centre, centre.Data.StudentId), "studentId", HttpStatusCode.Conflict));
        Assert.Equal(["already_enrolled"], await ErrorsAsync(await WaitAsync(centre, centre.Data.StudentId), "studentId", HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task The_last_seat_is_given_once()
    {
        using var centre = await CentreAsync();
        await SetCapacityAsync(centre, 3);
        var students = await StudentsAsync(centre, 8);

        var answers = await Task.WhenAll(students.Select(s => EnrollAsync(centre, s)));

        Assert.Equal(2, answers.Count(a => a.StatusCode == HttpStatusCode.Created));
        foreach (var refused in answers.Where(a => a.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(["group_full"], await ErrorsAsync(refused, "groupId", HttpStatusCode.Conflict));
        }

        Assert.Equal(3, (await GroupAsync(centre)).ActiveStudents);
        foreach (var answer in answers)
        {
            answer.Dispose();
        }
    }

    [Fact]
    public async Task The_same_student_twice_at_once_takes_one_seat()
    {
        using var centre = await CentreAsync();
        await SetCapacityAsync(centre, 5);
        var student = (await StudentsAsync(centre, 1))[0];

        var answers = await Task.WhenAll(EnrollAsync(centre, student), EnrollAsync(centre, student), EnrollAsync(centre, student));

        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Created);
        foreach (var refused in answers.Where(a => a.StatusCode != HttpStatusCode.Created))
        {
            Assert.Equal(["already_enrolled"], await ErrorsAsync(refused, "studentId", HttpStatusCode.Conflict));
        }

        Assert.Equal(2, (await GroupAsync(centre)).ActiveStudents);
    }

    // ---- The waiting list -------------------------------------------------------------------------

    [Fact]
    public async Task Waiting_students_keep_their_order_and_leave_the_list_when_enrolled()
    {
        using var centre = await CentreAsync();
        await SetCapacityAsync(centre, 1);
        var students = await StudentsAsync(centre, 3);

        // The list is in the order they came, not by name.
        var first = await ReadAsync<Entry>(await WaitAsync(centre, students[2], "  بعد العصر  "), HttpStatusCode.Created);
        await ReadAsync<Entry>(await WaitAsync(centre, students[0]), HttpStatusCode.Created);
        await ReadAsync<Entry>(await WaitAsync(centre, students[1]), HttpStatusCode.Created);

        Assert.Equal(("بعد العصر", "Seats Employee"), (first.Note, first.CreatedByName));
        Assert.Equal([students[2], students[0], students[1]], (await WaitingAsync(centre)).Select(e => e.StudentId));
        Assert.Equal(3, (await GroupAsync(centre)).Waiting);

        // Still full: being first in line does not open a seat.
        Assert.Equal(["group_full"], await ErrorsAsync(await EnrollAsync(centre, students[2]), "groupId", HttpStatusCode.Conflict));
        Assert.Equal(3, (await WaitingAsync(centre)).Count);

        using (var ended = await centre.Employee.PostAsync($"/api/groups/{centre.Group}/enrollments/{centre.Data.EnrollmentId}/end", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, ended.StatusCode);
        }

        await EnrollOkAsync(centre, students[2]);
        Assert.Equal([students[0], students[1]], (await WaitingAsync(centre)).Select(e => e.StudentId));
        var group = await GroupAsync(centre);
        Assert.Equal((1, 2), (group.ActiveStudents, group.Waiting));
    }

    [Fact]
    public async Task Nobody_waits_for_a_group_with_seats_and_nobody_waiting()
    {
        using var centre = await CentreAsync();
        var students = await StudentsAsync(centre, 2);

        Assert.Equal(["has_seats"], await ErrorsAsync(await WaitAsync(centre, students[0]), "groupId", HttpStatusCode.Conflict));
        await SetCapacityAsync(centre, 2);
        Assert.Equal(["has_seats"], await ErrorsAsync(await WaitAsync(centre, students[0]), "groupId", HttpStatusCode.Conflict));

        // Once somebody is waiting, a new student may join behind them even if a seat has opened.
        await SetCapacityAsync(centre, 1);
        await ReadAsync<Entry>(await WaitAsync(centre, students[0]), HttpStatusCode.Created);
        await SetCapacityAsync(centre, 2);
        await ReadAsync<Entry>(await WaitAsync(centre, students[1]), HttpStatusCode.Created);
        Assert.Equal(students, (await WaitingAsync(centre)).Select(e => e.StudentId));
    }

    [Fact]
    public async Task A_student_waits_once_and_the_entry_is_checked()
    {
        using var centre = await CentreAsync();
        await SetCapacityAsync(centre, 1);
        var students = await StudentsAsync(centre, 2);
        await ReadAsync<Entry>(await WaitAsync(centre, students[0]), HttpStatusCode.Created);

        Assert.Equal(["duplicate"], await ErrorsAsync(await WaitAsync(centre, students[0]), "studentId", HttpStatusCode.Conflict));
        Assert.Equal(["too_long"], await ErrorsAsync(await WaitAsync(centre, students[1], new string('x', 201)), "note"));
        Assert.Equal(["not_found"], await ErrorsAsync(await WaitAsync(centre, 999_999_999), "studentId"));
        using (var archived = await centre.Manager.PostAsync($"/api/students/{students[1]}/archive"))
        {
            Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        }

        Assert.Equal(["archived"], await ErrorsAsync(await WaitAsync(centre, students[1]), "studentId"));
        using (var archived = await centre.Manager.PostAsync($"/api/groups/{centre.Group}/archive"))
        {
            Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        }

        Assert.Equal(["archived"], await ErrorsAsync(await WaitAsync(centre, students[0]), "groupId"));
        Assert.Single(await WaitingAsync(centre));
    }

    [Fact]
    public async Task An_archived_student_stops_waiting()
    {
        using var centre = await CentreAsync();
        await SetCapacityAsync(centre, 1);
        var students = await StudentsAsync(centre, 2);
        await ReadAsync<Entry>(await WaitAsync(centre, students[0]), HttpStatusCode.Created);
        await ReadAsync<Entry>(await WaitAsync(centre, students[1]), HttpStatusCode.Created);

        foreach (var action in new[] { "archive", "restore" })
        {
            using var response = await centre.Manager.PostAsync($"/api/students/{students[0]}/{action}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal([students[1]], (await WaitingAsync(centre)).Select(e => e.StudentId));
        Assert.Equal(1, (await GroupAsync(centre)).Waiting);
    }

    [Fact]
    public async Task The_first_family_is_told_about_the_seat_in_whatsapp()
    {
        using var centre = await CentreAsync();
        await SetCapacityAsync(centre, 1);
        var students = await StudentsAsync(centre, 2);
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            await db.Students.Where(s => s.Id == students[0])
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.GuardianName, "أم سارة").SetProperty(x => x.GuardianPhone, "01012345678"));
        }

        await ReadAsync<Entry>(await WaitAsync(centre, students[0]), HttpStatusCode.Created);
        await ReadAsync<Entry>(await WaitAsync(centre, students[1]), HttpStatusCode.Created);
        var waiting = await WaitingAsync(centre);

        Assert.Equal("201012345678", waiting[0].Phone);
        Assert.StartsWith("السلام عليكم أم سارة\n", waiting[0].Text, StringComparison.Ordinal);
        Assert.Contains("Waiting 1", waiting[0].Text, StringComparison.Ordinal);
        Assert.Contains("Seats Group", waiting[0].Text, StringComparison.Ordinal);
        Assert.EndsWith(centre.Entity.Name, waiting[0].Text, StringComparison.Ordinal);
        Assert.Null(waiting[1].Phone);
        Assert.StartsWith("السلام عليكم\n", waiting[1].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Taking_a_student_off_the_list_and_who_did_what()
    {
        using var centre = await CentreAsync();
        await SetCapacityAsync(centre, 1);
        var students = await StudentsAsync(centre, 2);
        var removed = await ReadAsync<Entry>(await WaitAsync(centre, students[0]), HttpStatusCode.Created);
        await ReadAsync<Entry>(await WaitAsync(centre, students[1]), HttpStatusCode.Created);

        using (var response = await RemoveAsync(centre, removed.Id))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        using (var again = await RemoveAsync(centre, removed.Id))
        {
            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        }

        await SetCapacityAsync(centre, 2);
        await EnrollOkAsync(centre, students[1]);
        Assert.Empty(await WaitingAsync(centre));

        await using var db = fixture.CreateDbContext(centre.Entity);
        var entries = await db.AuditEntries.AsNoTracking()
            .Where(a => a.CentreId == centre.Entity.Id && (a.Action.StartsWith("students.waiting_") || a.Action == "students.enrolled"))
            .OrderBy(a => a.Id).Select(a => new { a.Action, a.Details }).ToListAsync();
        Assert.Equal(
            ["students.waiting_added", "students.waiting_added", "students.waiting_removed", "students.enrolled"],
            entries.Select(e => e.Action));
        Assert.Contains("\"fromWaitingList\":true", entries[^1].Details, StringComparison.Ordinal);
        Assert.Contains("Seats Group", entries[0].Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_the_students_permission_the_list_is_only_read()
    {
        using var centre = await CentreAsync();
        await SetCapacityAsync(centre, 1);
        var students = await StudentsAsync(centre, 2);
        var entry = await ReadAsync<Entry>(await WaitAsync(centre, students[0]), HttpStatusCode.Created);
        await using (var db = fixture.CreateDbContext())
        {
            await db.Users.Where(u => u.CentreId == centre.Entity.Id && u.Email == null)
                .ExecuteUpdateAsync(u => u.SetProperty(x => x.Permissions, default(StaffRights)));
        }

        Assert.Single(await WaitingAsync(centre));
        using var add = await WaitAsync(centre, students[1]);
        Assert.Equal(HttpStatusCode.Forbidden, add.StatusCode);
        using var remove = await RemoveAsync(centre, entry.Id);
        Assert.Equal(HttpStatusCode.Forbidden, remove.StatusCode);
    }

    [Fact]
    public async Task Another_centres_list_does_not_exist_here()
    {
        using var centre = await CentreAsync();
        using var other = await CentreAsync();
        await SetCapacityAsync(centre, 1);
        await SetCapacityAsync(other, 1);
        var foreign = (await StudentsAsync(other, 1))[0];
        var entry = await ReadAsync<Entry>(await WaitAsync(other, foreign), HttpStatusCode.Created);

        foreach (var response in new[]
        {
            await centre.Manager.GetAsync($"/api/groups/{other.Group}/waiting"),
            await centre.Manager.PostAsync($"/api/groups/{other.Group}/waiting", new { studentId = foreign }),
            await centre.Manager.SendAsync(HttpMethod.Delete, $"/api/groups/{other.Group}/waiting/{entry.Id}", null),
            await centre.Manager.SendAsync(HttpMethod.Delete, $"/api/groups/{centre.Group}/waiting/{entry.Id}", null),
        })
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
        }

        Assert.Equal(["not_found"], await ErrorsAsync(await WaitAsync(centre, foreign), "studentId"));
        Assert.Empty(await WaitingAsync(centre));
        Assert.Equal(0, (await GroupAsync(centre)).Waiting);
        Assert.Single(await WaitingAsync(other));
    }

    // ---- Helpers ---------------------------------------------------------------------------------

    private async Task<int[]> StudentsAsync(Centre centre, int count)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        var students = Enumerable.Range(1, count)
            .Select(i => new Student { FullName = $"Waiting {i}", GradeId = centre.Data.GradeId, JoinedOn = new DateOnly(2026, 9, 1) })
            .ToList();
        foreach (var student in students)
        {
            db.Add(student);
            await db.SaveChangesAsync();
        }

        return [.. students.Select(s => s.Id)];
    }

    private static Task<HttpResponseMessage> SaveCapacityAsync(Centre centre, int? capacity) =>
        centre.Manager.SendAsync(HttpMethod.Put, $"/api/groups/{centre.Group}", new
        {
            name = "Seats Group",
            subjectId = centre.Data.SubjectId,
            gradeId = centre.Data.GradeId,
            teacherId = centre.Data.TeacherId,
            monthlyFeePiasters = CentreData.FeePiasters,
            capacity,
        });

    private static async Task<GroupRow> SetCapacityAsync(Centre centre, int? capacity) =>
        await ReadAsync<GroupRow>(await SaveCapacityAsync(centre, capacity));

    private static async Task<GroupRow> GroupAsync(Centre centre)
    {
        var listed = await ReadAsync<List<GroupRow>>(await centre.Employee.GetAsync("/api/groups"));
        var one = await ReadAsync<GroupRow>(await centre.Employee.GetAsync($"/api/groups/{centre.Group}"));
        Assert.Equal(one, listed.Single(g => g.Id == centre.Group));
        return one;
    }

    private static Task<HttpResponseMessage> EnrollAsync(Centre centre, int student) =>
        centre.Employee.PostAsync($"/api/groups/{centre.Group}/enrollments", new { studentId = student });

    private static async Task EnrollOkAsync(Centre centre, int student) =>
        Assert.Equal(student, (await ReadAsync<EnrollmentRow>(await EnrollAsync(centre, student), HttpStatusCode.Created)).StudentId);

    private static Task<HttpResponseMessage> WaitAsync(Centre centre, int student, string? note = null) =>
        centre.Employee.PostAsync($"/api/groups/{centre.Group}/waiting", new { studentId = student, note });

    private static Task<HttpResponseMessage> RemoveAsync(Centre centre, int entry) =>
        centre.Employee.SendAsync(HttpMethod.Delete, $"/api/groups/{centre.Group}/waiting/{entry}", null);

    private static async Task<List<Entry>> WaitingAsync(Centre centre) =>
        await ReadAsync<List<Entry>>(await centre.Employee.GetAsync($"/api/groups/{centre.Group}/waiting"));

    private async Task<Centre> CentreAsync()
    {
        var slug = "s" + Guid.NewGuid().ToString("N")[..12];
        var host = slug + ".test";
        int centreId;
        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        {
            centreId = (await ReadAsync<CentreDetail>(
                await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = host, planId = Plan.FullId }),
                HttpStatusCode.Created)).Id;
        }

        ApplicationUser recorder;
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
            recorder = TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Seats Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));
            TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Seats Employee", null, "01000000009", TestUsers.Password, Roles.Employee)));
        }

        EduCore.Domain.Centres.Centre entity;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centreId);
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Seats", recorder);
        return new Centre(entity, host, data, await SignInAsync(host, $"manager@{host}"), await SignInAsync(host, "01000000009"));
    }

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field, HttpStatusCode expected = HttpStatusCode.BadRequest)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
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
}
