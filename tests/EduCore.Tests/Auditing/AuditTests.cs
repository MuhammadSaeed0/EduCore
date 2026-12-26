using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Auditing;

/// <summary>
/// The audit trail: money and archive actions leave an entry saved with the change, platform
/// actions land in the centre's trail, a manager only ever sees their own centre's trail, and
/// entries cannot be changed or deleted. Money tests use their own month (no other test uses it).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AuditTests(ApiFixture fixture)
{
    private const string Month = "2023-04";

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        await fixture.KeepPasswordsAsync(host);
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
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

    private static async Task<List<AuditItem>> TrailAsync(BrowserSession browser, string url) =>
        [.. (await ReadAsync<PagedResult<AuditItem>>(await browser.GetAsync(url))).Items];

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private static AuditItem Single(IEnumerable<AuditItem> trail, string action, object entityRef) =>
        Assert.Single(trail, e => e.Action == action && e.EntityRef == Convert.ToString(entityRef, System.Globalization.CultureInfo.InvariantCulture));

    private static JsonElement Details(AuditItem item)
    {
        Assert.NotNull(item.Details);
        return JsonDocument.Parse(item.Details).RootElement;
    }

    private static async Task<int> StudentAsync(BrowserSession browser, CentreData centre) =>
        (await ReadAsync<StudentView>(
            await browser.PostAsync("/api/students", new { fullName = Unique("Audit Student"), gradeId = centre.GradeId }),
            HttpStatusCode.Created)).Id;

    // ---- Money ---------------------------------------------------------------------------

    [Fact]
    public async Task Money_actions_are_recorded_with_who_did_them()
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        var teacher = await ReadAsync<TeacherView>(await manager.PostAsync("/api/teachers", new { fullName = Unique("Audit Teacher") }), HttpStatusCode.Created);
        var group = await ReadAsync<GroupView>(await manager.PostAsync("/api/groups", new
        {
            name = Unique("Audit Group"),
            subjectId = fixture.Alnoor.SubjectId,
            gradeId = fixture.Alnoor.GradeId,
            teacherId = teacher.Id,
            monthlyFeePiasters = 20000,
        }), HttpStatusCode.Created);
        var studentId = await StudentAsync(manager, fixture.Alnoor);
        var enrollment = await ReadAsync<EnrollmentView>(
            await manager.PostAsync($"/api/groups/{group.Id}/enrollments", new { studentId, enrolledOn = Month + "-01" }), HttpStatusCode.Created);
        await ReadAsync<EnrollmentView>(
            await manager.PostAsync($"/api/groups/{group.Id}/enrollments/{enrollment.Id}/end", new { leftOn = Month + "-30" }));

        await ReadAsync<GenerateResult>(await manager.PostAsync($"/api/charges/generate?month={Month}"));
        var charge = Assert.Single((await ReadAsync<PagedResult<ChargeView>>(await manager.GetAsync($"/api/charges?month={Month}&studentId={studentId}"))).Items);
        await ReadAsync<ChargeView>(await manager.SendAsync(HttpMethod.Put, $"/api/charges/{charge.Id}/discount", new { discountPiasters = 5000, reason = "Sibling" }));
        var payment = await ReadAsync<PaymentView>(await manager.PostAsync("/api/payments", new
        {
            studentId,
            paidOn = Month + "-15",
            allocations = new[] { new { chargeId = charge.Id, amountPiasters = 15000 } },
        }), HttpStatusCode.Created);
        await ReadAsync<PaymentView>(await manager.PostAsync($"/api/payments/{payment.Id}/void", new { reason = "Wrong student" }));

        var payments = await TrailAsync(manager, "/api/audit?area=payments");
        Assert.All(payments, e => Assert.StartsWith("payments.", e.Action, StringComparison.Ordinal));
        var created = Single(payments, AuditActions.PaymentCreated, payment.ReceiptNumber);
        Assert.Equal("Alnoor Manager", created.ActorName);
        Assert.False(created.ByPlatform);
        Assert.Equal(15000, Details(created).GetProperty("amountPiasters").GetInt32());
        var voided = Single(payments, AuditActions.PaymentVoided, payment.ReceiptNumber);
        Assert.Equal("Wrong student", Details(voided).GetProperty("reason").GetString());
        Assert.True(voided.Id > created.Id);

        var charges = await TrailAsync(manager, "/api/audit?area=charges");
        Assert.Equal(1, Details(Single(charges, AuditActions.ChargesGenerated, Month)).GetProperty("created").GetInt32());
        Assert.Equal("Sibling", Details(Single(charges, AuditActions.ChargeDiscountSet, charge.Id)).GetProperty("reason").GetString());

        var students = await TrailAsync(manager, "/api/audit?area=students");
        Assert.Equal(Month + "-30", Details(Single(students, AuditActions.EnrollmentEnded, enrollment.Id)).GetProperty("leftOn").GetString());
    }

    [Fact]
    public async Task A_refused_action_leaves_no_entry()
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using var refused = await manager.PostAsync("/api/payments/999999/void", new { reason = "Nothing" });
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);

        var studentId = await StudentAsync(manager, fixture.Alnoor);
        await ReadAsync<StudentView>(await manager.PostAsync($"/api/students/{studentId}/restore"));   // already active: no change

        var trail = await TrailAsync(manager, "/api/audit");
        Assert.DoesNotContain(trail, e => e.Action == AuditActions.StudentRestored
            && e.EntityRef == studentId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    // ---- Students, groups and attendance ---------------------------------------------------

    [Fact]
    public async Task Students_groups_and_attendance_work_is_recorded_with_details()
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        var studentName = Unique("Audit Pupil");
        var student = await ReadAsync<StudentView>(await manager.PostAsync("/api/students", new
        {
            fullName = studentName,
            gradeId = fixture.Alnoor.GradeId,
            joinedOn = "2023-05-02",
        }), HttpStatusCode.Created);
        await ReadAsync<StudentView>(await manager.SendAsync(HttpMethod.Put, $"/api/students/{student.Id}", new
        {
            fullName = studentName,
            gradeId = fixture.Alnoor.GradeId,
            phone = "01012345678",
            school = "Audit School",
        }));
        var teacher = await ReadAsync<TeacherView>(await manager.PostAsync("/api/teachers", new { fullName = Unique("Audit Tutor") }), HttpStatusCode.Created);
        var group = await ReadAsync<GroupView>(await manager.PostAsync("/api/groups", new
        {
            name = Unique("Audit Class"),
            subjectId = fixture.Alnoor.SubjectId,
            gradeId = fixture.Alnoor.GradeId,
            teacherId = teacher.Id,
            monthlyFeePiasters = 25000,
        }), HttpStatusCode.Created);
        var enrollment = await ReadAsync<EnrollmentView>(
            await manager.PostAsync($"/api/groups/{group.Id}/enrollments", new { studentId = student.Id, enrolledOn = "2023-05-02" }),
            HttpStatusCode.Created);
        await ReadAsync<JsonElement>(await manager.SendAsync(HttpMethod.Put, $"/api/groups/{group.Id}/sessions/2023-05-03", new
        {
            records = new[] { new { studentId = student.Id, status = 2 } },
        }));

        var trail = await TrailAsync(manager, "/api/audit?area=students");
        Assert.All(trail, e => Assert.StartsWith("students.", e.Action, StringComparison.Ordinal));

        var created = Details(Single(trail, AuditActions.StudentCreated, student.Id));
        Assert.Equal(studentName, created.GetProperty("name").GetString());
        Assert.Equal("2023-05-02", created.GetProperty("joinedOn").GetString());
        Assert.False(string.IsNullOrEmpty(created.GetProperty("grade").GetString()));

        // An edit names what changed, not the new phone or school themselves.
        var updated = Single(trail, AuditActions.StudentUpdated, student.Id);
        Assert.Equal(["phone", "school"], Details(updated).GetProperty("changed").EnumerateArray().Select(c => c.GetString()).Order());
        Assert.DoesNotContain("01012345678", updated.Details!, StringComparison.Ordinal);

        Assert.Equal(teacher.FullName, Details(Single(trail, AuditActions.TeacherCreated, teacher.Id)).GetProperty("name").GetString());

        var groupCreated = Details(Single(trail, AuditActions.GroupCreated, group.Id));
        Assert.Equal(group.Name, groupCreated.GetProperty("name").GetString());
        Assert.Equal(teacher.FullName, groupCreated.GetProperty("teacher").GetString());
        Assert.Equal(25000, groupCreated.GetProperty("monthlyFeePiasters").GetInt32());

        var enrolled = Details(Single(trail, AuditActions.Enrolled, enrollment.Id));
        Assert.Equal(studentName, enrolled.GetProperty("studentName").GetString());
        Assert.Equal(group.Name, enrolled.GetProperty("group").GetString());

        var attendance = Single(trail, AuditActions.AttendanceSaved, group.Id);
        Assert.Equal("group", attendance.EntityType);
        Assert.Equal("2023-05-03", Details(attendance).GetProperty("date").GetString());
        Assert.Equal(1, Details(attendance).GetProperty("absent").GetInt32());
        Assert.Equal(0, Details(attendance).GetProperty("present").GetInt32());

        // Every entry of the six carries its details, and the trail stays one page at a time.
        Assert.All(trail, e => Assert.False(string.IsNullOrWhiteSpace(e.Details), e.Action));
        var page = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=students"));
        Assert.True(page.Items.Count <= AuditLog.PageSize);
    }

    // ---- Isolation and access --------------------------------------------------------------

    [Fact]
    public async Task A_manager_sees_only_their_own_centre_trail()
    {
        // Mostakbal needs the trail too for this test; it is on the basic plan.
        await SetPlanAsync(Plan.FullId);
        try
        {
            await EachSeesItsOwnTrailAsync();
        }
        finally
        {
            await SetPlanAsync(Plan.BasicId);
        }

        async Task SetPlanAsync(int planId)
        {
            await using var db = fixture.CreateDbContext();
            await db.Centres.Where(c => c.Id == fixture.Centres.Mostakbal.Id).ExecuteUpdateAsync(s => s.SetProperty(c => c.PlanId, planId));
        }
    }

    private async Task EachSeesItsOwnTrailAsync()
    {
        using var alnoor = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using var mostakbal = await SignInAsync("mostakbal.test", "manager@mostakbal.test");
        var alnoorStudent = await StudentAsync(alnoor, fixture.Alnoor);
        var mostakbalStudent = await StudentAsync(mostakbal, fixture.Mostakbal);
        await ReadAsync<StudentView>(await alnoor.PostAsync($"/api/students/{alnoorStudent}/archive"));
        await ReadAsync<StudentView>(await mostakbal.PostAsync($"/api/students/{mostakbalStudent}/archive"));

        var alnoorTrail = await TrailAsync(alnoor, "/api/audit?area=students");
        var mostakbalTrail = await TrailAsync(mostakbal, "/api/audit?area=students");

        Assert.Equal("Alnoor Manager", Single(alnoorTrail, AuditActions.StudentArchived, alnoorStudent).ActorName);
        Assert.Equal("Mostakbal Manager", Single(mostakbalTrail, AuditActions.StudentArchived, mostakbalStudent).ActorName);
        Assert.DoesNotContain(mostakbalTrail, e => e.ActorName.StartsWith("Alnoor", StringComparison.Ordinal));
        Assert.DoesNotContain(alnoorTrail, e => e.ActorName.StartsWith("Mostakbal", StringComparison.Ordinal));

        await using var db = fixture.CreateDbContext();
        var mostakbalIds = mostakbalTrail.Select(e => e.Id).ToList();
        Assert.All(
            await db.AuditEntries.Where(e => mostakbalIds.Contains(e.Id)).Select(e => e.CentreId).ToListAsync(),
            centreId => Assert.Equal(fixture.Centres.Mostakbal.Id, centreId));
    }

    [Fact]
    public async Task Employees_and_strangers_cannot_read_the_trail()
    {
        using var employee = await SignInAsync("alnoor.test", "01000000002");
        using var forbidden = await employee.GetAsync("/api/audit");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        using var anonymous = new BrowserSession(fixture.Factory, "alnoor.test");
        using var signedOut = await anonymous.GetAsync("/api/audit");
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);

        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using var badArea = await manager.GetAsync("/api/audit?area=secrets");
        Assert.Equal(HttpStatusCode.BadRequest, badArea.StatusCode);
    }

    [Fact]
    public async Task Switching_the_trail_off_hides_it_but_keeps_recording()
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using (var off = await manager.SendAsync(HttpMethod.Put, "/api/features/audit_log", new { enabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        int studentId;
        try
        {
            using var hidden = await manager.GetAsync("/api/audit");
            Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);

            studentId = await StudentAsync(manager, fixture.Alnoor);
            using var archive = await manager.PostAsync($"/api/students/{studentId}/archive");
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        }
        finally
        {
            using var on = await manager.SendAsync(HttpMethod.Put, "/api/features/audit_log", new { enabled = true });
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }

        var trail = await TrailAsync(manager, "/api/audit");
        Assert.Contains(trail, e => e.EntityRef == studentId.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Entries_cannot_be_changed_or_deleted()
    {
        using (var manager = await SignInAsync("alnoor.test", "manager@alnoor.test"))
        {
            var studentId = await StudentAsync(manager, fixture.Alnoor);
            await ReadAsync<StudentView>(await manager.PostAsync($"/api/students/{studentId}/archive"));
        }

        await using (var db = fixture.CreateDbContext(fixture.Centres.Alnoor))
        {
            var entry = await db.AuditEntries.OrderByDescending(e => e.Id).FirstAsync();
            entry.ActorName = "Someone else";
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }

        await using (var db = fixture.CreateDbContext(fixture.Centres.Alnoor))
        {
            db.AuditEntries.Remove(await db.AuditEntries.OrderByDescending(e => e.Id).FirstAsync());
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
    }

    // ---- Platform administration ----------------------------------------------------------

    [Fact]
    public async Task Platform_actions_land_in_the_centre_trail_and_its_manager_sees_them()
    {
        using var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test");
        var slug = "a" + Guid.NewGuid().ToString("N")[..12];
        var centre = await ReadAsync<CentreDetail>(
            await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = slug + ".test", planId = Plan.BasicId }),
            HttpStatusCode.Created);
        await ReadAsync<CentreDetail>(await admin.SendAsync(HttpMethod.Put, $"/api/platform/centres/{centre.Id}/plan", new { planId = Plan.FullId }));
        await ReadAsync<CentreDetail>(await admin.PostAsync($"/api/platform/centres/{centre.Id}/domains", new { hostName = "www." + slug + ".test" }));
        var email = $"manager@{slug}.test";
        var managerView = await ReadAsync<ManagerView>(
            await admin.PostAsync($"/api/platform/centres/{centre.Id}/managers", new { fullName = "Audit Manager", email, password = TestUsers.Password }),
            HttpStatusCode.Created);

        var trail = await TrailAsync(admin, $"/api/platform/centres/{centre.Id}/audit");
        Assert.Equal(
            [AuditActions.ManagerAdded, AuditActions.DomainAdded, AuditActions.CentrePlanSet, AuditActions.CentreCreated],
            trail.Select(e => e.Action));
        Assert.All(trail, e => Assert.True(e.ByPlatform));
        Assert.All(trail, e => Assert.Equal("Platform Admin", e.ActorName));
        Assert.Equal("full", Details(trail[2]).GetProperty("plan").GetString());
        Assert.Equal(managerView.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), trail[0].EntityRef);

        // The centre's manager sees the same entries, then their own actions on top.
        using var manager = await SignInAsync(slug + ".test", email);
        await ReadAsync<JsonElement>(await manager.SendAsync(HttpMethod.Put, "/api/features/attendance", new { enabled = false }));
        using (var changed = await manager.PostAsync("/api/auth/password", new { currentPassword = TestUsers.Password, newPassword = TestUsers.Password + "x" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        }

        var own = await TrailAsync(manager, "/api/audit");
        Assert.Equal(
            [AuditActions.PasswordChanged, AuditActions.FeatureSet, AuditActions.ManagerAdded, AuditActions.DomainAdded, AuditActions.CentrePlanSet, AuditActions.CentreCreated],
            own.Select(e => e.Action));
        Assert.False(own[0].ByPlatform);
        Assert.Equal("Audit Manager", Details(own[0]).GetProperty("fullName").GetString());
        Assert.Equal("Audit Manager", own[1].ActorName);
        Assert.Equal("attendance", own[1].EntityRef);

        using var settings = await manager.GetAsync("/api/audit?area=settings");
        Assert.Equal(2, (await ReadAsync<PagedResult<AuditItem>>(settings)).Total);

        using var unknown = await admin.GetAsync("/api/platform/centres/999999/audit");
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }
}
