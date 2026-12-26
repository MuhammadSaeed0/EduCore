using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Platform;

/// <summary>
/// What a new centre gets on each plan: the features the basic plan leaves out are refused on the
/// server, and each plan caps students and staff accounts unless the platform sets another cap.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PlanSplitTests(ApiFixture fixture)
{
    private const string Centres = "/api/platform/centres";

    private sealed record Item(int Id);

    private sealed record NewCentre(CentreDetail Detail, BrowserSession Manager, int GradeId) : IDisposable
    {
        public int Id => Detail.Id;

        public void Dispose() => Manager.Dispose();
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

    private async Task<BrowserSession> AdminAsync()
    {
        var browser = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync("admin@platform.test", TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private async Task<NewCentre> CentreAsync(BrowserSession admin, int planId)
    {
        var slug = "s" + Guid.NewGuid().ToString("N")[..12];
        var detail = await ReadAsync<CentreDetail>(
            await admin.PostAsync(Centres, new { slug, name = "Centre " + slug, hostName = slug + ".test", planId }), HttpStatusCode.Created);
        var email = $"manager@{slug}.test";
        await ReadAsync<ManagerView>(
            await admin.PostAsync($"{Centres}/{detail.Id}/managers", new { fullName = "Split Manager", email, password = TestUsers.Password }),
            HttpStatusCode.Created);
        await fixture.KeepPasswordsAsync(slug + ".test");
        var manager = new BrowserSession(fixture.Factory, slug + ".test");
        using (var login = await manager.LoginAsync(email, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var grade = await ReadAsync<Item>(await manager.PostAsync("/api/grades", new { name = "Split Grade", sortOrder = 1 }), HttpStatusCode.Created);
        return new NewCentre(detail, manager, grade.Id);
    }

    private static async Task AssertDisabledAsync(BrowserSession browser, HttpMethod method, string path, object? body = null)
    {
        using var response = await browser.SendAsync(method, path, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {path}: {response.StatusCode} {text}");
        using var json = JsonDocument.Parse(text);
        Assert.Equal("feature_disabled", json.RootElement.GetProperty("code").GetString());
    }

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

    private static async Task<LimitState> LimitAsync(BrowserSession browser, string path, string key) =>
        (await ReadAsync<List<LimitState>>(await browser.GetAsync(path))).Single(l => l.Key == key);

    private static async Task<LimitState> SetAsync(BrowserSession admin, int centreId, string key, int? value) =>
        (await ReadAsync<List<LimitState>>(await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centreId}/limits",
            new { limits = new[] { new { key, value, isUnlimited = value is null } } }))).Single(l => l.Key == key);

    private static async Task MoveAsync(BrowserSession admin, int centreId, int planId) =>
        await ReadAsync<CentreDetail>(await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centreId}/plan", new { planId }));

    private static Task<HttpResponseMessage> AddStudentAsync(NewCentre centre, string name) =>
        centre.Manager.PostAsync("/api/students", new { fullName = name, gradeId = centre.GradeId });

    private async Task AddStudentsAsync(NewCentre centre, int count)
    {
        Domain.Centres.Centre entity;
        await using (var global = fixture.CreateDbContext())
        {
            entity = await global.Centres.AsNoTracking().SingleAsync(c => c.Id == centre.Id);
        }

        await using var db = fixture.CreateDbContext(entity);
        db.Students.AddRange(Enumerable.Range(1, count).Select(i =>
            new Student { FullName = $"Split Student {i}", GradeId = centre.GradeId, JoinedOn = new DateOnly(2026, 9, 1) }));
        await db.SaveChangesAsync();
    }

    // ---- Features ---------------------------------------------------------------------------

    [Theory]
    [InlineData(Plan.BasicId, new string[0])]
    [InlineData(Plan.StandardId, new[] { "alerts", "centre_look", "exams", "expenses", "report_link", "teacher_accounts", "theme_switcher", "trend", "waiting_list" })]
    [InlineData(Plan.FullId, new[]
    {
        "advanced_branding", "alerts", "audit_log", "centre_look", "exams", "expenses", "report_link", "teacher_accounts", "teacher_payroll",
        "theme_switcher", "trend", "waiting_list",
    })]
    public async Task Each_plan_has_its_features(int planId, string[] beyondBasic)
    {
        using var admin = await AdminAsync();
        using var centre = await CentreAsync(admin, planId);
        Assert.False(centre.Detail.IsEarlyCentre);
        var features = await ReadAsync<CentreFeatures>(await centre.Manager.GetAsync("/api/features"));
        Assert.Equal(
            beyondBasic.Concat(["attendance", "billing", "monthly_report"]).Order(StringComparer.Ordinal),
            features.Features.Where(f => f.InPlan).Select(f => f.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_basic_plan_refuses_what_it_leaves_out()
    {
        using var admin = await AdminAsync();
        using var centre = await CentreAsync(admin, Plan.BasicId);
        var manager = centre.Manager;
        var teacher = await ReadAsync<Item>(await manager.PostAsync("/api/teachers", new { fullName = "Split Teacher" }), HttpStatusCode.Created);
        var student = await ReadAsync<Item>(await AddStudentAsync(centre, "Split Student"), HttpStatusCode.Created);
        var subject = await ReadAsync<Item>(await manager.PostAsync("/api/subjects", new { name = "Split Subject" }), HttpStatusCode.Created);
        var group = await ReadAsync<Item>(await manager.PostAsync("/api/groups", new
        {
            name = "Split Group",
            subjectId = subject.Id,
            gradeId = centre.GradeId,
            teacherId = teacher.Id,
            monthlyFeePiasters = 10000,
            capacity = 1,
            schedules = new[] { new { day = 6, startTime = "16:00:00", endTime = "18:00:00" } },
        }), HttpStatusCode.Created);

        var account = $"/api/teachers/{teacher.Id}/account";
        await AssertDisabledAsync(manager, HttpMethod.Get, account);
        await AssertDisabledAsync(manager, HttpMethod.Post, account, new { phone = "01011112222", password = TestUsers.Password });
        await AssertDisabledAsync(manager, HttpMethod.Put, account + "/active", new { active = true });
        await AssertDisabledAsync(manager, HttpMethod.Post, account + "/password");
        await AssertDisabledAsync(manager, HttpMethod.Put, account + "/phones", new { showStudentPhones = true });
        await AssertDisabledAsync(manager, HttpMethod.Delete, account);

        var links = $"/api/students/{student.Id}/report-links";
        await AssertDisabledAsync(manager, HttpMethod.Post, links + "?month=2026-12");
        await AssertDisabledAsync(manager, HttpMethod.Get, links);
        await AssertDisabledAsync(manager, HttpMethod.Delete, links + "/1");

        await AssertDisabledAsync(manager, HttpMethod.Get, "/api/alerts");
        await AssertDisabledAsync(manager, HttpMethod.Post, "/api/alerts/groups/dismiss", new { version = "x" });
        await AssertDisabledAsync(manager, HttpMethod.Get, "/api/alerts/settings");
        await AssertDisabledAsync(manager, HttpMethod.Put, "/api/alerts/settings", new { absencesInARow = 3, dueAfterDay = 5 });
        await AssertDisabledAsync(manager, HttpMethod.Get, "/api/reports/trend");
        await AssertDisabledAsync(manager, HttpMethod.Get, "/api/audit");

        var waiting = $"/api/groups/{group.Id}/waiting";
        await AssertDisabledAsync(manager, HttpMethod.Get, waiting);
        await AssertDisabledAsync(manager, HttpMethod.Post, waiting, new { studentId = student.Id });
        await AssertDisabledAsync(manager, HttpMethod.Delete, waiting + "/1");

        // The teacher's own record and the group with its size stay in every plan.
        foreach (var path in new[] { $"/api/teachers/{teacher.Id}", $"/api/groups/{group.Id}", $"/api/students/{student.Id}/monthly-report?month=2026-12" })
        {
            using var allowed = await manager.GetAsync(path);
            Assert.True(allowed.StatusCode == HttpStatusCode.OK, $"{path}: {allowed.StatusCode}");
        }

        using (var archived = await manager.PostAsync($"/api/teachers/{teacher.Id}/archive"))
        {
            Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        }

        await MoveAsync(admin, centre.Id, Plan.StandardId);
        foreach (var path in new[] { account, links, "/api/alerts", "/api/alerts/settings", "/api/reports/trend", waiting })
        {
            using var allowed = await manager.GetAsync(path);
            Assert.True(allowed.StatusCode == HttpStatusCode.OK, $"{path}: {allowed.StatusCode}");
        }

        await AssertDisabledAsync(manager, HttpMethod.Get, "/api/audit");
    }

    [Fact]
    public async Task Moving_to_the_basic_plan_closes_teacher_accounts_and_links_already_sent()
    {
        using var admin = await AdminAsync();
        using var centre = await CentreAsync(admin, Plan.StandardId);
        var host = centre.Detail.Slug + ".test";
        var teacher = await ReadAsync<Item>(await centre.Manager.PostAsync("/api/teachers", new { fullName = "Split Teacher" }), HttpStatusCode.Created);
        using (var made = await centre.Manager.PostAsync($"/api/teachers/{teacher.Id}/account", new { phone = "01011112222", password = TestUsers.Password }))
        {
            Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        }

        await fixture.KeepPasswordsAsync(host);
        using var signedIn = new BrowserSession(fixture.Factory, host);
        using (var login = await signedIn.LoginAsync("01011112222", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var student = await ReadAsync<Item>(await centre.Manager.PostAsync("/api/students",
            new { fullName = "Split Student", gradeId = centre.GradeId, phone = "01033334444" }), HttpStatusCode.Created);
        var month = DateTime.UtcNow.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        using var sent = JsonDocument.Parse(await (await centre.Manager.PostAsync($"/api/students/{student.Id}/report-links?month={month}")).Content.ReadAsStringAsync());
        var token = sent.RootElement.GetProperty("url").GetString()!.Split("/r/")[1];
        using var family = new BrowserSession(fixture.Factory, host);
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/api/teacher/groups")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await family.GetAsync($"/api/shared-reports/{token}")).StatusCode);

        await MoveAsync(admin, centre.Id, Plan.BasicId);
        await AssertDisabledAsync(signedIn, HttpMethod.Get, "/api/teacher/groups");
        // To the family the link is simply gone, like one that ended.
        Assert.Equal(HttpStatusCode.NotFound, (await family.GetAsync($"/api/shared-reports/{token}")).StatusCode);

        // Nothing was deleted: both work again on a plan that has them.
        await MoveAsync(admin, centre.Id, Plan.StandardId);
        Assert.Equal(HttpStatusCode.OK, (await signedIn.GetAsync("/api/teacher/groups")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await family.GetAsync($"/api/shared-reports/{token}")).StatusCode);
    }

    // ---- Limits -----------------------------------------------------------------------------

    [Theory]
    [InlineData(Plan.BasicId, 150, 3)]
    [InlineData(Plan.StandardId, 400, 6)]
    [InlineData(Plan.FullId, 800, 10)]
    public async Task Each_plan_caps_students_and_staff_accounts(int planId, int students, int staff)
    {
        using var admin = await AdminAsync();
        using var centre = await CentreAsync(admin, planId);
        var limits = await ReadAsync<List<LimitState>>(await centre.Manager.GetAsync("/api/limits"));
        Assert.Equal(
            [(LimitKeys.Students, students), (LimitKeys.Staff, staff)],
            limits.Where(l => !l.IsUnlimited).Select(l => (l.Key, l.Value!.Value)));

        var summary = (await ReadAsync<List<CentreSummary>>(await admin.GetAsync(Centres))).Single(c => c.Id == centre.Id);
        Assert.Equal((students, staff), (
            summary.Limits.Single(l => l.Key == LimitKeys.Students).Value!.Value, summary.Limits.Single(l => l.Key == LimitKeys.Staff).Value!.Value));
    }

    [Fact]
    public async Task Students_stop_at_the_plans_cap_and_a_bigger_plan_makes_room()
    {
        using var admin = await AdminAsync();
        using var centre = await CentreAsync(admin, Plan.BasicId);
        await AddStudentsAsync(centre, 149);
        var last = await ReadAsync<Item>(await AddStudentAsync(centre, "Student 150"), HttpStatusCode.Created);
        Assert.Equal("وصلت للحد المسموح: ١٥٠ طالب.", await RefusalAsync(await AddStudentAsync(centre, "Student 151")));

        // An archived student cannot come back over the cap either.
        using (var archived = await centre.Manager.PostAsync($"/api/students/{last.Id}/archive"))
        {
            Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        }

        await ReadAsync<Item>(await AddStudentAsync(centre, "Student 151"), HttpStatusCode.Created);
        Assert.Equal("وصلت للحد المسموح: ١٥٠ طالب.", await RefusalAsync(await centre.Manager.PostAsync($"/api/students/{last.Id}/restore")));

        await MoveAsync(admin, centre.Id, Plan.StandardId);
        using var restored = await centre.Manager.PostAsync($"/api/students/{last.Id}/restore");
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
    }

    [Fact]
    public async Task Staff_accounts_stop_at_the_plans_cap_and_teacher_accounts_do_not_count()
    {
        using var admin = await AdminAsync();
        using var centre = await CentreAsync(admin, Plan.StandardId);
        Task<HttpResponseMessage> AddAsync(int i) => centre.Manager.PostAsync("/api/users",
            new { fullName = $"Split Staff {i}", phone = $"0102000000{i}", role = "Employee", password = TestUsers.Password });
        var teacher = await ReadAsync<Item>(await centre.Manager.PostAsync("/api/teachers", new { fullName = "Split Teacher" }), HttpStatusCode.Created);
        using (var made = await centre.Manager.PostAsync($"/api/teachers/{teacher.Id}/account", new { phone = "01011112222", password = TestUsers.Password }))
        {
            Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        }

        var first = await ReadAsync<Item>(await AddAsync(1), HttpStatusCode.Created);
        for (var i = 2; i <= 5; i++)
        {
            await ReadAsync<Item>(await AddAsync(i), HttpStatusCode.Created);
        }

        Assert.Equal("وصلت للحد المسموح: ٦ حساب.", await RefusalAsync(await AddAsync(6)));

        // The platform's list counts the same six.
        var summary = (await ReadAsync<List<CentreSummary>>(await admin.GetAsync(Centres))).Single(c => c.Id == centre.Id);
        Assert.Equal(6, summary.Limits.Single(l => l.Key == LimitKeys.Staff).Usage);
        Assert.Equal(6, (await LimitAsync(centre.Manager, "/api/limits", LimitKeys.Staff)).Usage);

        // A stopped account cannot be started again over the cap either.
        var active = $"/api/users/{first.Id}/active";
        using (var stopped = await centre.Manager.SendAsync(HttpMethod.Put, active, new { active = false }))
        {
            Assert.Equal(HttpStatusCode.OK, stopped.StatusCode);
        }

        await ReadAsync<Item>(await AddAsync(6), HttpStatusCode.Created);
        Assert.Equal("وصلت للحد المسموح: ٦ حساب.", await RefusalAsync(await centre.Manager.SendAsync(HttpMethod.Put, active, new { active = true })));
    }

    /// <summary>Early centres could always bring one back over a cap the platform set; that stays.</summary>
    [Fact]
    public async Task An_early_centre_still_brings_back_a_student_or_an_account_over_the_platforms_cap()
    {
        using var admin = await AdminAsync();
        using var centre = await CentreAsync(admin, Plan.BasicId);
        await using (var db = fixture.CreateDbContext())
        {
            await db.Centres.Where(c => c.Id == centre.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.IsEarlyCentre, true));
        }

        var student = await ReadAsync<Item>(await AddStudentAsync(centre, "Early Student"), HttpStatusCode.Created);
        var account = await ReadAsync<Item>(await centre.Manager.PostAsync("/api/users",
            new { fullName = "Early Staff", phone = "01020000009", role = "Employee", password = TestUsers.Password }), HttpStatusCode.Created);
        var active = $"/api/users/{account.Id}/active";
        Assert.Equal(HttpStatusCode.OK, (await centre.Manager.PostAsync($"/api/students/{student.Id}/archive")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await centre.Manager.SendAsync(HttpMethod.Put, active, new { active = false })).StatusCode);
        await SetAsync(admin, centre.Id, LimitKeys.Students, 0);
        await SetAsync(admin, centre.Id, LimitKeys.Staff, 1);

        // Adding stops at the platform's cap, as it always did.
        await RefusalAsync(await AddStudentAsync(centre, "One More"));
        Assert.Equal(HttpStatusCode.OK, (await centre.Manager.PostAsync($"/api/students/{student.Id}/restore")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await centre.Manager.SendAsync(HttpMethod.Put, active, new { active = true })).StatusCode);
    }

    [Fact]
    public async Task The_platform_may_set_another_cap_or_none_and_go_back_to_the_plans()
    {
        using var admin = await AdminAsync();
        using var centre = await CentreAsync(admin, Plan.FullId);
        var path = $"{Centres}/{centre.Id}/limits";

        // Saving the form as it stands keeps following the plan.
        await SetAsync(admin, centre.Id, LimitKeys.Students, 800);
        await MoveAsync(admin, centre.Id, Plan.BasicId);
        Assert.Equal(150, (await LimitAsync(admin, path, LimitKeys.Students)).Value);

        var raised = await SetAsync(admin, centre.Id, LimitKeys.Students, 1200);
        Assert.Equal((1200, 150), (raised.Value!.Value, raised.PlanValue!.Value));
        var none = await SetAsync(admin, centre.Id, LimitKeys.Students, null);
        Assert.Equal((null, true), (none.Value, none.IsUnlimited));

        // No cap stays no cap in the platform's list too, and on another plan.
        var summary = (await ReadAsync<List<CentreSummary>>(await admin.GetAsync(Centres))).Single(c => c.Id == centre.Id);
        Assert.Null(summary.Limits.Single(l => l.Key == LimitKeys.Students).Value);
        await MoveAsync(admin, centre.Id, Plan.StandardId);
        Assert.True((await LimitAsync(admin, path, LimitKeys.Students)).IsUnlimited);

        // The plan's own number puts the centre back on its plan.
        await SetAsync(admin, centre.Id, LimitKeys.Students, 400);
        await MoveAsync(admin, centre.Id, Plan.FullId);
        Assert.Equal(800, (await LimitAsync(admin, path, LimitKeys.Students)).Value);
    }

    [Fact]
    public async Task The_bell_tells_when_the_plans_cap_is_near_but_not_when_there_is_none()
    {
        using var admin = await AdminAsync();
        using var centre = await CentreAsync(admin, Plan.StandardId);
        await AddStudentsAsync(centre, 380);
        async Task<List<string>> KindsAsync() =>
            (await ReadAsync<List<JsonElement>>(await centre.Manager.GetAsync("/api/alerts"))).Select(a => a.GetProperty("kind").GetString()!).ToList();

        Assert.Contains("limits", await KindsAsync());
        await SetAsync(admin, centre.Id, LimitKeys.Students, null);
        Assert.DoesNotContain("limits", await KindsAsync());
    }

    // ---- The centre's look ------------------------------------------------------------------

    private sealed record Look(string? PrimaryColor, int Density, string? ReceiptFooter, JsonElement Tokens, JsonElement Themes);

    private sealed record Info(Look Branding);

    [Fact]
    public async Task The_basic_plan_keeps_the_logo_and_footer_but_not_colours_fonts_or_designs()
    {
        using var admin = await AdminAsync();
        using var centre = await CentreAsync(admin, Plan.BasicId);
        Task<HttpResponseMessage> SaveAsync(object input) => centre.Manager.SendAsync(HttpMethod.Put, "/api/branding", input);
        async Task<Look> LookAsync() => (await ReadAsync<Info>(await centre.Manager.GetAsync("/api/centre"))).Branding;
        var plain = JsonSerializer.Serialize((await LookAsync()).Tokens);

        using (var footer = await SaveAsync(new { general = new { layout = 1, loginStyle = 1, receiptFooter = "شكرا" } }))
        {
            Assert.Equal(HttpStatusCode.OK, footer.StatusCode);
        }

        foreach (var (input, field) in new (object, string)[]
        {
            (new { colors = new { primaryColor = "#7c2d12" } }, "colors"),
            (new { textColors = new { textColor = "#111111" } }, "textColors"),
            (new { fonts = new { font = 2 } }, "fonts"),
            (new { shape = new { density = 2 } }, "shape"),
            (new { themes = new { defaultTheme = "classic" } }, "themes"),
        })
        {
            using var refused = await SaveAsync(input);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            using var json = JsonDocument.Parse(await refused.Content.ReadAsStringAsync());
            Assert.Equal("not_in_plan", json.RootElement.GetProperty("errors").GetProperty(field)[0].GetString());
        }

        // Chosen on a bigger plan, kept but not shown on the basic one.
        await MoveAsync(admin, centre.Id, Plan.StandardId);
        using (var coloured = await SaveAsync(new { colors = new { primaryColor = "#7c2d12" }, fonts = new { font = 2 }, shape = new { density = 2 } }))
        {
            Assert.Equal(HttpStatusCode.OK, coloured.StatusCode);
        }

        async Task<string> ThemeColourAsync()
        {
            using var response = await centre.Manager.GetAsync("/manifest.webmanifest");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("theme_color").GetString()!;
        }

        var standard = await LookAsync();
        Assert.Equal("#7c2d12", standard.PrimaryColor);
        Assert.Equal(2, standard.Density);
        var coloredBar = await ThemeColourAsync();

        await MoveAsync(admin, centre.Id, Plan.BasicId);
        var basic = await LookAsync();
        Assert.Null(basic.PrimaryColor);
        Assert.Equal((1, "شكرا"), (basic.Density, basic.ReceiptFooter));
        Assert.Equal(plain, JsonSerializer.Serialize(basic.Tokens));
        Assert.NotEqual(coloredBar, await ThemeColourAsync());

        await MoveAsync(admin, centre.Id, Plan.StandardId);
        Assert.Equal("#7c2d12", (await LookAsync()).PrimaryColor);
    }
}
