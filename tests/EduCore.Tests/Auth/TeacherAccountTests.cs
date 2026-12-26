using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using EduCore.Domain.Academics;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Exams;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Infrastructure.Teaching;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Auth;

/// <summary>
/// A teacher's own account: made and run by managers from the teacher's page, and reaching only
/// the teacher's own groups of the teacher's own centre through /api/teacher. Each test makes its own
/// centres on the full plan: teacher A (the seeded group and student) with an account, and teacher B
/// with another group and student.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class TeacherAccountTests(ApiFixture fixture)
{
    private const string TeacherPhone = "01000000009";
    private const string StudentBPhone = "01200000002";
    private static readonly string Session = CentreData.SessionDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private sealed record Centre(
        int Id, string Host, BrowserSession Manager, int ManagerId, CentreData Data, int TeacherBId, int GroupBId, int StudentBId, int ExamBId);

    private async Task<Centre> CentreAsync(bool account = true)
    {
        var slug = "t" + Guid.NewGuid().ToString("N")[..12];
        var host = slug + ".test";
        int centreId;
        using (var admin = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost))
        {
            using (var login = await admin.LoginAsync("admin@platform.test", TestUsers.Password))
            {
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            }

            centreId = (await ReadAsync<CentreDetail>(
                await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = host, planId = Plan.FullId }),
                HttpStatusCode.Created)).Id;
        }

        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
        var manager = TestUsers.Created(await accounts.CreateCentreUserAsync(
            centreId, new NewUser("Teach Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));

        EduCore.Domain.Centres.Centre entity;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centreId);
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Teach", manager);
        int teacherB, groupB, studentB, examB;
        await using (var db = fixture.CreateDbContext(entity))
        {
            var group = await db.Groups.SingleAsync(g => g.Id == data.GroupId);
            var other = new Teacher { FullName = "Other Teacher" };
            var otherGroup = new Group { Name = "Other Group", SubjectId = group.SubjectId, GradeId = group.GradeId, Teacher = other, MonthlyFeePiasters = 30000 };
            var student = new Student { FullName = "Other Student", Phone = StudentBPhone, GradeId = group.GradeId, JoinedOn = new DateOnly(2026, 9, 1) };
            var exam = new EduCore.Domain.Exams.Exam { Group = otherGroup, Title = "Other exam", HeldOn = new DateOnly(2026, 9, 10), MaxScore = 20 };
            db.AddRange(other, otherGroup, student, exam,
                new Enrollment { Student = student, Group = otherGroup, EnrolledOn = new DateOnly(2026, 9, 1) });
            await db.SaveChangesAsync();
            (teacherB, groupB, studentB, examB) = (other.Id, otherGroup.Id, student.Id, exam.Id);
        }

        var managerSession = await SignInAsync(host, $"manager@{host}");
        foreach (var feature in new[] { "exams", "teacher_payroll" })
        {
            using var on = await managerSession.SendAsync(HttpMethod.Put, $"/api/features/{feature}", new { enabled = true });
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }

        if (account)
        {
            await ReadAsync<TeacherAccountView>(
                await managerSession.PostAsync($"/api/teachers/{data.TeacherId}/account", new { phone = TeacherPhone, password = TestUsers.Password }),
                HttpStatusCode.Created);
        }

        return new Centre(centreId, host, managerSession, manager.Id, data, teacherB, groupB, studentB, examB);
    }

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        await fixture.KeepPasswordsAsync(host);
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private Task<BrowserSession> TeacherAsync(Centre centre) => SignInAsync(centre.Host, TeacherPhone);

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

    private static async Task<HttpStatusCode> StatusAsync(BrowserSession browser, HttpMethod method, string path, object? body = null)
    {
        using var response = await browser.SendAsync(method, path, body);
        return response.StatusCode;
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            if (text.Length == 0)
            {
                return null;
            }

            using var json = JsonDocument.Parse(text);
            return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
        }
    }

    [Fact]
    public async Task A_manager_links_one_account_to_a_teacher_and_runs_it_from_the_teachers_page()
    {
        var centre = await CentreAsync(account: false);
        var path = $"/api/teachers/{centre.Data.TeacherId}/account";

        var none = await ReadAsync<TeacherAccountView>(await centre.Manager.GetAsync(path));
        Assert.False(none.Exists);

        using (var weak = await centre.Manager.PostAsync(path, new { phone = TeacherPhone, password = "short" }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
            Assert.Contains("weak_password", await weak.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var made = await ReadAsync<TeacherAccountView>(
            await centre.Manager.PostAsync(path, new { phone = TeacherPhone, password = TestUsers.Password }), HttpStatusCode.Created);
        Assert.True(made.Exists);
        Assert.True(made.IsActive);
        Assert.False(made.ShowStudentPhones);
        Assert.Equal(TeacherPhone, made.Phone);

        // One account per teacher; archived teachers and other centres' teachers get none.
        Assert.Equal("duplicate", await CodeOrFieldAsync(await centre.Manager.PostAsync(path, new { email = "t@x.test", password = TestUsers.Password })));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(centre.Manager, HttpMethod.Get, "/api/teachers/999999/account"));
        var other = await CentreAsync(account: false);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(centre.Manager, HttpMethod.Post,
            $"/api/teachers/{other.Data.TeacherId}/account", new { phone = "01000000010", password = TestUsers.Password }));
        using (var archive = await centre.Manager.PostAsync($"/api/teachers/{centre.TeacherBId}/archive"))
        {
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        }

        Assert.Equal("archived", await CodeOrFieldAsync(await centre.Manager.PostAsync(
            $"/api/teachers/{centre.TeacherBId}/account", new { phone = "01000000010", password = TestUsers.Password })));

        // Not a staff account: not on /staff, and the staff endpoints cannot change it.
        var staff = await ReadAsync<List<StaffView>>(await centre.Manager.GetAsync("/api/users"));
        Assert.DoesNotContain(staff, s => s.Phone == TeacherPhone);
        int userId;
        await using (var db = fixture.CreateDbContext())
        {
            userId = await db.Users.Where(u => u.TeacherId == centre.Data.TeacherId).Select(u => u.Id).SingleAsync();
        }

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(centre.Manager, HttpMethod.Put, $"/api/users/{userId}/role", new { role = Roles.Manager }));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(centre.Manager, HttpMethod.Delete, $"/api/users/{userId}"));

        // The teacher signs in as a teacher, with no staff permissions.
        using var teacher = await TeacherAsync(centre);
        using (var me = await teacher.GetAsync("/api/auth/me"))
        {
            var json = JsonNode.Parse(await me.Content.ReadAsStringAsync())!;
            Assert.Equal(["Teacher"], json["roles"]!.AsArray().Select(r => r!.GetValue<string>()));
            Assert.Empty(json["permissions"]!.AsArray());
            Assert.Equal("Teach Teacher", json["fullName"]!.GetValue<string>());
        }

        // Employees cannot run teachers' accounts.
        var employee = await ReadAsync<StaffView>(await centre.Manager.PostAsync("/api/users",
            new { fullName = "Desk", phone = "01000000008", role = Roles.Employee, password = TestUsers.Password }), HttpStatusCode.Created);
        using var desk = await SignInAsync(centre.Host, "01000000008");
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(desk, HttpMethod.Get, path));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(desk, HttpMethod.Put, $"{path}/active", new { active = false }));
        Assert.True(employee.Id > 0);

        // Password, phones, off and on again; each audited.
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(centre.Manager, HttpMethod.Post, $"{path}/password"));
        Assert.True((await ReadAsync<TeacherAccountView>(await centre.Manager.SendAsync(HttpMethod.Put, $"{path}/phones", new { showStudentPhones = true }))).ShowStudentPhones);
        Assert.False((await ReadAsync<TeacherAccountView>(await centre.Manager.SendAsync(HttpMethod.Put, $"{path}/active", new { active = false }))).IsActive);
        Assert.True((await ReadAsync<TeacherAccountView>(await centre.Manager.SendAsync(HttpMethod.Put, $"{path}/active", new { active = true }))).IsActive);

        await using (var db = fixture.CreateDbContext())
        {
            var actions = await db.AuditEntries.IgnoreQueryFilters()
                .Where(a => a.CentreId == centre.Id && a.EntityType == "teacher" && a.EntityRef == centre.Data.TeacherId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Select(a => a.Action)
                .ToListAsync();
            Assert.Equal(
                new[]
                {
                    AuditActions.TeacherAccountAdded, AuditActions.TeacherAccountPasswordSet, AuditActions.TeacherAccountPhonesSet,
                    AuditActions.TeacherAccountDeactivated, AuditActions.TeacherAccountReactivated,
                }.Order(),
                actions.Order());
        }

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(centre.Manager, HttpMethod.Delete, path));
        Assert.False((await ReadAsync<TeacherAccountView>(await centre.Manager.GetAsync(path))).Exists);
    }

    [Fact]
    public async Task A_teacher_reaches_their_own_groups_and_nothing_else()
    {
        var centre = await CentreAsync();
        using var teacher = await TeacherAsync(centre);
        var own = centre.Data.GroupId;

        var groups = await ReadAsync<List<TeacherGroupView>>(await teacher.GetAsync("/api/teacher/groups"));
        Assert.Equal([own], groups.Select(g => g.Id));
        Assert.DoesNotContain("monthlyFee", await (await teacher.GetAsync("/api/teacher/groups")).Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        // Own group: everything opens.
        foreach (var path in new[]
        {
            $"/api/teacher/groups/{own}",
            $"/api/teacher/groups/{own}/students",
            $"/api/teacher/groups/{own}/students/{centre.Data.StudentId}",
            $"/api/teacher/groups/{own}/sessions?from=2026-09-01&to=2026-09-30",
            $"/api/teacher/groups/{own}/sessions/{Session}",
            "/api/teacher/exams",
            "/api/teacher/payroll?month=2026-09",
        })
        {
            Assert.True(HttpStatusCode.OK == await StatusAsync(teacher, HttpMethod.Get, path), path);
        }

        // Another teacher's group, exam or student, and another centre's group: as if they did not exist.
        var other = await CentreAsync(account: false);
        foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Get, $"/api/teacher/groups/{centre.GroupBId}", null),
            (HttpMethod.Get, $"/api/teacher/groups/{centre.GroupBId}/students", null),
            (HttpMethod.Get, $"/api/teacher/groups/{centre.GroupBId}/students/{centre.StudentBId}", null),
            (HttpMethod.Get, $"/api/teacher/groups/{own}/students/{centre.StudentBId}", null),
            (HttpMethod.Get, $"/api/teacher/groups/{centre.GroupBId}/sessions", null),
            (HttpMethod.Get, $"/api/teacher/groups/{centre.GroupBId}/sessions/{Session}", null),
            (HttpMethod.Put, $"/api/teacher/groups/{centre.GroupBId}/sessions/{Session}", new { records = Array.Empty<object>() }),
            (HttpMethod.Get, $"/api/teacher/exams/{centre.ExamBId}", null),
            (HttpMethod.Put, $"/api/teacher/exams/{centre.ExamBId}", new { title = "x", heldOn = "2026-09-10", maxScore = 20 }),
            (HttpMethod.Put, $"/api/teacher/exams/{centre.ExamBId}/results", new { results = Array.Empty<object>() }),
            (HttpMethod.Get, $"/api/teacher/groups/{other.Data.GroupId}", null),
            (HttpMethod.Get, $"/api/teacher/groups/{other.Data.GroupId}/students", null),
            (HttpMethod.Put, $"/api/teacher/groups/{other.Data.GroupId}/sessions/{Session}", new { records = Array.Empty<object>() }),
        })
        {
            Assert.True(HttpStatusCode.NotFound == await StatusAsync(teacher, method, path, body), $"{method} {path}");
        }

        // The other teacher's exams are not listed, even when asked for by group.
        var exams = await ReadAsync<PagedResult<ExamSummary>>(await teacher.GetAsync($"/api/teacher/exams?groupId={centre.GroupBId}"));
        Assert.Empty(exams.Items);

        // Staff endpoints, money above all, refuse the Teacher role.
        foreach (var (method, path) in new (HttpMethod, string)[]
        {
            (HttpMethod.Get, "/api/groups"),
            (HttpMethod.Get, $"/api/groups/{own}"),
            (HttpMethod.Get, "/api/students"),
            (HttpMethod.Get, $"/api/students/{centre.Data.StudentId}"),
            (HttpMethod.Get, $"/api/groups/{own}/sessions/{Session}"),
            (HttpMethod.Get, "/api/exams"),
            (HttpMethod.Get, "/api/teachers"),
            (HttpMethod.Get, "/api/payments"),
            (HttpMethod.Get, $"/api/payments/{centre.Data.PaymentId}"),
            (HttpMethod.Get, "/api/charges?month=2026-09"),
            (HttpMethod.Get, "/api/reports/daily"),
            (HttpMethod.Get, "/api/reports/monthly?month=2026-09"),
            (HttpMethod.Get, "/api/reports/overdue"),
            (HttpMethod.Get, "/api/reminders?month=2026-09"),
            (HttpMethod.Get, "/api/payroll?month=2026-09"),
            (HttpMethod.Get, "/api/payroll/payouts"),
            (HttpMethod.Get, "/api/expenses"),
            (HttpMethod.Get, "/api/audit"),
            (HttpMethod.Get, "/api/users"),
            (HttpMethod.Get, "/api/setup"),
            (HttpMethod.Post, "/api/payments"),
        })
        {
            Assert.True(HttpStatusCode.Forbidden == await StatusAsync(teacher, method, path, method == HttpMethod.Post ? new { } : null), $"{method} {path}");
        }

        // The menu needs the centre's features.
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(teacher, HttpMethod.Get, "/api/features"));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(teacher, HttpMethod.Put, "/api/features/exams", new { enabled = false }));
    }

    [Fact]
    public async Task A_teacher_takes_attendance_without_phone_numbers_unless_the_manager_allows_them()
    {
        var centre = await CentreAsync();
        using var teacher = await TeacherAsync(centre);
        var own = centre.Data.GroupId;
        var sheetPath = $"/api/teacher/groups/{own}/sessions/{Session}";

        var sheet = await ReadAsync<JsonObject>(await teacher.GetAsync(sheetPath));
        Assert.All(sheet["students"]!.AsArray(), row => Assert.Null(row!["studentPhone"]?.GetValue<string>()));
        var roster = await ReadAsync<List<TeacherStudentRow>>(await teacher.GetAsync($"/api/teacher/groups/{own}/students"));
        var row = Assert.Single(roster);
        Assert.Null(row.Phone);
        Assert.True(row.IsMember);
        Assert.Equal(1, row.Present);

        var saved = await ReadAsync<JsonObject>(await teacher.SendAsync(HttpMethod.Put, sheetPath, new
        {
            notes = "Revision",
            records = new[] { new { studentId = centre.Data.StudentId, status = (int)EduCore.Domain.Attendance.AttendanceStatus.Absent } },
        }));
        Assert.All(saved["students"]!.AsArray(), r => Assert.Null(r!["studentPhone"]?.GetValue<string>()));

        // Audited with the teacher as the actor.
        await using (var db = fixture.CreateDbContext())
        {
            var entry = await db.AuditEntries.IgnoreQueryFilters()
                .Where(a => a.CentreId == centre.Id && a.Action == AuditActions.AttendanceSaved)
                .OrderByDescending(a => a.Id)
                .FirstAsync();
            Assert.Equal("Teach Teacher", entry.ActorName);
        }

        var history = await ReadAsync<TeacherStudentHistory>(await teacher.GetAsync($"/api/teacher/groups/{own}/students/{centre.Data.StudentId}"));
        Assert.Equal(EduCore.Domain.Attendance.AttendanceStatus.Absent, Assert.Single(history.Attendance).Status);
        Assert.Null(history.Phone);

        // The manager lets the teacher see phones: from the next request.
        using (var on = await centre.Manager.SendAsync(HttpMethod.Put, $"/api/teachers/{centre.Data.TeacherId}/account/phones", new { showStudentPhones = true }))
        {
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }

        sheet = await ReadAsync<JsonObject>(await teacher.GetAsync(sheetPath));
        Assert.Equal("01200000001", sheet["students"]![0]!["studentPhone"]!.GetValue<string>());
        Assert.Equal("01200000001", Assert.Single(await ReadAsync<List<TeacherStudentRow>>(await teacher.GetAsync($"/api/teacher/groups/{own}/students"))).Phone);
    }

    [Fact]
    public async Task A_teacher_sets_exams_and_enters_marks_for_their_own_groups()
    {
        var centre = await CentreAsync();
        using var teacher = await TeacherAsync(centre);

        using (var elsewhere = await teacher.PostAsync("/api/teacher/exams", new { groupId = centre.GroupBId, title = "Quiz", heldOn = Session, maxScore = 10 }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, elsewhere.StatusCode);
            Assert.Contains("groupId", await elsewhere.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        var exam = await ReadAsync<ExamSheet>(
            await teacher.PostAsync("/api/teacher/exams", new { groupId = centre.Data.GroupId, title = "Quiz", heldOn = Session, maxScore = 10 }),
            HttpStatusCode.Created);
        var marked = await ReadAsync<ExamSheet>(await teacher.SendAsync(HttpMethod.Put, $"/api/teacher/exams/{exam.Id}/results", new
        {
            results = new[] { new { studentId = centre.Data.StudentId, score = 8.5m, isAbsent = false } },
        }));
        Assert.Equal(8.5m, Assert.Single(marked.Students).Score);

        var list = await ReadAsync<PagedResult<ExamSummary>>(await teacher.GetAsync("/api/teacher/exams"));
        Assert.Equal([exam.Id], list.Items.Select(e => e.Id));

        await using var db = fixture.CreateDbContext();
        var entry = await db.AuditEntries.IgnoreQueryFilters()
            .Where(a => a.CentreId == centre.Id && a.Action == AuditActions.ExamResultsSaved)
            .SingleAsync();
        Assert.Equal("Teach Teacher", entry.ActorName);
    }

    [Fact]
    public async Task A_teacher_sees_only_their_own_pay_and_only_with_the_feature_on()
    {
        var centre = await CentreAsync();
        foreach (var group in new[] { centre.Data.GroupId, centre.GroupBId })
        {
            using var rule = await centre.Manager.SendAsync(HttpMethod.Put, $"/api/payroll/rules/{group}", new { kind = 2, amountPiasters = 5000, from = "2026-01-01" });
            Assert.Equal(HttpStatusCode.OK, rule.StatusCode);
        }

        using (var pay = await centre.Manager.PostAsync("/api/payroll/payouts", new { teacherId = centre.Data.TeacherId, month = "2026-09-01", amountPiasters = 2000, paidOn = "2026-09-28" }))
        {
            Assert.Equal(HttpStatusCode.Created, pay.StatusCode);
        }

        using var teacher = await TeacherAsync(centre);
        var mine = await ReadAsync<TeacherPayrollView>(await teacher.GetAsync("/api/teacher/payroll?month=2026-09"));
        var line = Assert.Single(mine.Lines);
        Assert.Equal(centre.Data.GroupId, line.GroupId);
        Assert.Equal(5000, mine.DuePiasters);
        Assert.Equal(2000, mine.PaidPiasters);
        Assert.Equal(3000, mine.RemainingPiasters);
        Assert.Equal(2000, Assert.Single(mine.Payouts).AmountPiasters);

        using (var off = await centre.Manager.SendAsync(HttpMethod.Put, "/api/features/teacher_payroll", new { enabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        Assert.Equal("feature_disabled", await CodeAsync(await teacher.GetAsync("/api/teacher/payroll?month=2026-09")));
        using (var off = await centre.Manager.SendAsync(HttpMethod.Put, "/api/features/exams", new { enabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        Assert.Equal("feature_disabled", await CodeAsync(await teacher.GetAsync("/api/teacher/exams")));
    }

    [Fact]
    public async Task Turning_the_account_off_or_archiving_the_teacher_ends_access_at_the_next_request()
    {
        var centre = await CentreAsync();
        using var teacher = await TeacherAsync(centre);
        var path = $"/api/teachers/{centre.Data.TeacherId}/account";
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(teacher, HttpMethod.Get, "/api/teacher/groups"));

        using (var off = await centre.Manager.SendAsync(HttpMethod.Put, $"{path}/active", new { active = false }))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        Assert.Equal("no_teacher", await CodeAsync(await teacher.GetAsync("/api/teacher/groups")));
        using (var again = new BrowserSession(fixture.Factory, centre.Host))
        {
            using var login = await again.LoginAsync(TeacherPhone, TestUsers.Password);
            Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        }

        using (var on = await centre.Manager.SendAsync(HttpMethod.Put, $"{path}/active", new { active = true }))
        {
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }

        using var back = await TeacherAsync(centre);
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(back, HttpMethod.Get, "/api/teacher/groups"));

        using (var archive = await centre.Manager.PostAsync($"/api/teachers/{centre.Data.TeacherId}/archive"))
        {
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        }

        Assert.Equal("no_teacher", await CodeAsync(await back.GetAsync("/api/teacher/groups")));
        Assert.False((await ReadAsync<TeacherAccountView>(await centre.Manager.GetAsync(path))).IsActive);
        using (var restore = await centre.Manager.PostAsync($"/api/teachers/{centre.Data.TeacherId}/restore"))
        {
            Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        }

        // Restoring the teacher does not turn the account back on by itself.
        Assert.False((await ReadAsync<TeacherAccountView>(await centre.Manager.GetAsync(path))).IsActive);
    }

    /// <summary>The error code of a 409 (in "code" or the first field error), for conflict answers.</summary>
    private static async Task<string?> CodeOrFieldAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.BadRequest, $"{response.StatusCode}: {text}");
            using var json = JsonDocument.Parse(text);
            if (json.RootElement.TryGetProperty("errors", out var errors))
            {
                foreach (var field in errors.EnumerateObject())
                {
                    return field.Value[0].GetString();
                }
            }

            return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
        }
    }
}
