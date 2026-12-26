using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using EduCore.Api.Controllers;
using EduCore.Api.Features;
using EduCore.Api.Platform;
using EduCore.Infrastructure.Features;
using EduCore.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Tests.Features;

/// <summary>
/// Plans and features: scenario 3 (switched-off features cannot be reached through the API)
/// and scenario 5 (a centre cannot switch on a feature outside its plan). Alnoor is on the full
/// plan and Mostakbal on the basic plan.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class FeatureTests(ApiFixture fixture)
{
    private const string Alnoor = "alnoor.test";
    private const string Mostakbal = "mostakbal.test";

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private Task<BrowserSession> AlnoorManagerAsync() => SignInAsync(Alnoor, "manager@alnoor.test");

    private Task<BrowserSession> AlnoorEmployeeAsync() => SignInAsync(Alnoor, "01000000002");

    private Task<BrowserSession> MostakbalManagerAsync() => SignInAsync(Mostakbal, "manager@mostakbal.test");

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

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        using (response)
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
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

    private static Task<HttpResponseMessage> ToggleAsync(BrowserSession browser, string key, bool enabled) =>
        browser.SendAsync(HttpMethod.Put, $"/api/features/{key}", new { enabled });

    /// <summary>Switches a feature for the test, and back to its default afterwards.</summary>
    private async Task WithFeatureAsync(string key, bool enabled, Func<Task> test)
    {
        using var manager = await AlnoorManagerAsync();
        await ReadAsync<FeatureState>(await ToggleAsync(manager, key, enabled));
        try
        {
            await test();
        }
        finally
        {
            await ReadAsync<FeatureState>(await ToggleAsync(manager, key, FeatureKeys.Find(key)!.OnByDefault));
        }
    }

    private static async Task AssertDisabledAsync(BrowserSession browser, HttpMethod method, string path, object? body = null)
    {
        var response = await browser.SendAsync(method, path, body);
        Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {path}: {response.StatusCode}");
        Assert.Equal("feature_disabled", await ProblemCodeAsync(response));
    }

    private static async Task AssertAllowedAsync(BrowserSession browser, string path)
    {
        using var response = await browser.GetAsync(path);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {path}: {response.StatusCode}");
    }

    private static string Month => CentreData.ChargeMonth.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Basic_features_start_on_and_full_plan_features_start_off()
    {
        using var alnoor = await AlnoorEmployeeAsync();
        var full = await ReadAsync<CentreFeatures>(await alnoor.GetAsync("/api/features"));
        Assert.Equal("full", full.PlanCode);
        Assert.All(full.Features, f => Assert.True(f.InPlan));
        Assert.All(full.Features.Where(f => f.Tier == FeatureTier.Basic && !f.PlatformOnly), f => Assert.True(f.IsEnabled));
        Assert.All(full.Features.Where(f => f.Tier != FeatureTier.Basic), f => Assert.False(f.IsEnabled));

        // The design switcher is in every plan but off until the platform switches it on.
        var switcher = full.Features.Single(f => f.Key == FeatureKeys.ThemeSwitcher);
        Assert.True(switcher.InPlan);
        Assert.False(switcher.IsEnabled);
        Assert.True(switcher.PlatformOnly);

        using var mostakbal = await MostakbalManagerAsync();
        var basic = await ReadAsync<CentreFeatures>(await mostakbal.GetAsync("/api/features"));
        Assert.Equal("basic", basic.PlanCode);
        Assert.All(basic.Features.Where(f => f.Tier != FeatureTier.Basic), f => Assert.False(f.InPlan));

        var centre = await ReadAsync<CentreInfoResponse>(await alnoor.GetAsync("/api/centre"));
        Assert.Equal([FeatureKeys.Attendance, FeatureKeys.AuditLog, FeatureKeys.Billing, FeatureKeys.MonthlyReport], centre.Features.Order());
    }

    // Scenario 3: a feature that is off cannot be reached through the API, by anyone in the centre.
    [Fact]
    public async Task Attendance_switched_off_is_refused_for_the_centre_only()
    {
        var own = fixture.Alnoor;
        var date = CentreData.SessionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using var employee = await AlnoorEmployeeAsync();
        using var other = await MostakbalManagerAsync();

        await WithFeatureAsync(FeatureKeys.Attendance, false, async () =>
        {
            await AssertDisabledAsync(employee, HttpMethod.Get, $"/api/groups/{own.GroupId}/sessions");
            await AssertDisabledAsync(employee, HttpMethod.Get, $"/api/groups/{own.GroupId}/sessions/{date}");
            await AssertDisabledAsync(employee, HttpMethod.Put, $"/api/groups/{own.GroupId}/sessions/{date}",
                new { notes = (string?)null, records = new[] { new { studentId = own.StudentId, status = 2 } } });
            await AssertDisabledAsync(employee, HttpMethod.Get, $"/api/students/{own.StudentId}/attendance");
            await AssertDisabledAsync(employee, HttpMethod.Post, $"/api/groups/{own.GroupId}/scan", new { code = "1-1" });
            await AssertDisabledAsync(employee, HttpMethod.Get, $"/api/students/{own.StudentId}/cards");
            await AssertDisabledAsync(employee, HttpMethod.Get, $"/api/groups/{own.GroupId}/cards");

            // Core features keep working, and so does the other centre.
            await AssertAllowedAsync(employee, $"/api/groups/{own.GroupId}");
            await AssertAllowedAsync(other, $"/api/groups/{fixture.Mostakbal.GroupId}/sessions");

            var centre = await ReadAsync<CentreInfoResponse>(await employee.GetAsync("/api/centre"));
            Assert.DoesNotContain(FeatureKeys.Attendance, centre.Features);
        });

        await AssertAllowedAsync(employee, $"/api/groups/{own.GroupId}/sessions/{date}");
    }

    [Fact]
    public async Task Billing_switched_off_closes_charges_payments_balances_and_reports()
    {
        var own = fixture.Alnoor;
        using var manager = await AlnoorManagerAsync();

        await WithFeatureAsync(FeatureKeys.Billing, false, async () =>
        {
            await AssertDisabledAsync(manager, HttpMethod.Get, $"/api/charges?month={Month}");
            await AssertDisabledAsync(manager, HttpMethod.Get, $"/api/charges/{own.ChargeId}");
            await AssertDisabledAsync(manager, HttpMethod.Post, $"/api/charges/generate?month={Month}");
            await AssertDisabledAsync(manager, HttpMethod.Put, $"/api/charges/{own.ChargeId}/discount", new { discountPiasters = 0, reason = (string?)null });
            await AssertDisabledAsync(manager, HttpMethod.Get, "/api/payments");
            await AssertDisabledAsync(manager, HttpMethod.Get, $"/api/payments/{own.PaymentId}");
            await AssertDisabledAsync(manager, HttpMethod.Post, "/api/payments",
                new { studentId = own.StudentId, allocations = new[] { new { chargeId = own.ChargeId, amountPiasters = 100 } } });
            await AssertDisabledAsync(manager, HttpMethod.Post, $"/api/payments/{own.PaymentId}/void", new { reason = "x" });
            await AssertDisabledAsync(manager, HttpMethod.Get, $"/api/students/{own.StudentId}/balance");
            await AssertDisabledAsync(manager, HttpMethod.Get, "/api/reports/overdue");
            await AssertDisabledAsync(manager, HttpMethod.Get, $"/api/reminders?month={Month}");
            await AssertDisabledAsync(manager, HttpMethod.Post, $"/api/reminders?month={Month}", new { studentId = own.StudentId });
            await AssertDisabledAsync(manager, HttpMethod.Get, $"/api/reports/monthly?month={Month}");
        });

        await WithFeatureAsync(FeatureKeys.MonthlyReport, false, async () =>
        {
            await AssertDisabledAsync(manager, HttpMethod.Get, $"/api/reports/monthly?month={Month}");
            await AssertAllowedAsync(manager, "/api/reports/overdue");
        });

        await AssertAllowedAsync(manager, $"/api/reports/monthly?month={Month}");
    }

    // Scenario 5: a centre cannot switch on a feature its plan does not include.
    [Fact]
    public async Task Centres_cannot_switch_on_features_outside_their_plan()
    {
        using var basic = await MostakbalManagerAsync();
        Assert.Contains("not_in_plan", await ErrorCodesAsync(await ToggleAsync(basic, FeatureKeys.Exams, true), "key"));
        var after = await ReadAsync<CentreFeatures>(await basic.GetAsync("/api/features"));
        Assert.False(after.Features.Single(f => f.Key == FeatureKeys.Exams).IsEnabled);

        using var unknown = await ToggleAsync(basic, "everything", true);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        // The full plan includes it.
        await WithFeatureAsync(FeatureKeys.Exams, true, async () =>
        {
            using var full = await AlnoorEmployeeAsync();
            var features = await ReadAsync<CentreFeatures>(await full.GetAsync("/api/features"));
            Assert.True(features.Features.Single(f => f.Key == FeatureKeys.Exams).IsEnabled);

            // ...for Alnoor only.
            var other = await ReadAsync<CentreFeatures>(await basic.GetAsync("/api/features"));
            Assert.False(other.Features.Single(f => f.Key == FeatureKeys.Exams).IsEnabled);
        });
    }

    [Fact]
    public async Task Only_managers_switch_features_and_signed_out_users_get_401()
    {
        using var employee = await AlnoorEmployeeAsync();
        using var refused = await ToggleAsync(employee, FeatureKeys.Attendance, false);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        var features = await ReadAsync<CentreFeatures>(await employee.GetAsync("/api/features"));
        Assert.True(features.Features.Single(f => f.Key == FeatureKeys.Attendance).IsEnabled);

        using var anonymous = new BrowserSession(fixture.Factory, Alnoor);
        using var signedOut = await anonymous.GetAsync($"/api/charges?month={Month}");
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
    }

    [Fact]
    public async Task Nothing_is_on_for_a_suspended_centre()
    {
        await using var db = fixture.CreateDbContext(fixture.Centres.Suspended);
        var tenant = new FixedTenant(fixture.Centres.Suspended);
        var service = new FeatureService(db, tenant, new EduCore.Infrastructure.Auditing.AuditLog(db, tenant, new NoActor()));
        Assert.Empty(await service.EnabledKeysAsync());
        Assert.False(await service.IsEnabledAsync(FeatureKeys.Attendance));
    }

    /// <summary>
    /// Controllers that are part of every plan. Any other controller action must name the
    /// feature it belongs to, so a new endpoint cannot skip the plan check by accident.
    /// </summary>
    private static readonly Type[] CoreControllers =
    [
        typeof(AuthController),
        typeof(BrandingController),
        typeof(CentreController),
        typeof(FeaturesController),
        typeof(GradesController),
        typeof(GroupsController),
        typeof(HealthController),
        typeof(LimitsController),
        typeof(SetupController),
        typeof(StudentImportController),
        typeof(StudentsController),
        typeof(SubjectsController),
        typeof(TeachersController),
        // A teacher's own groups are core like the groups list; its attendance, exams and pay
        // actions name their features one by one.
        typeof(TeacherPortalController),
        typeof(UsersController),
        // Job titles belong with the staff accounts.
        typeof(StaffTitlesController),
        // A copy of the centre's own data is part of every plan: it is the centre's data.
        typeof(CentreExportController),
        // The bell is core; the service leaves out the alerts of features the centre does not have.
        typeof(AlertsController),
        // A link shows the student's own report, core like the report in StudentsController, whose
        // sections are left out when their feature is off.
        typeof(ReportLinksController),
        // Cancelled and make-up sessions are part of a group's schedule, core like the groups.
        typeof(SessionChangesController),
        // The home page's six months; the service leaves out the series of features that are off.
        typeof(TrendController),
    ];

    [Fact]
    public void Every_endpoint_is_core_platform_or_belongs_to_a_feature()
    {
        var controllers = typeof(EduCoreControllerBase).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(ControllerBase).IsAssignableFrom(t))
            .ToList();
        Assert.NotEmpty(controllers);

        var core = CoreControllers.ToHashSet();
        // Platform administration is outside centre plans; it is only reachable on platform hosts.
        var platform = controllers.Where(c => c.GetCustomAttributes<PlatformOnlyAttribute>(inherit: true).Any()).ToHashSet();
        Assert.Contains(typeof(PlatformController), platform);
        Assert.DoesNotContain(platform, c => core.Contains(c) || c.GetCustomAttributes<RequireFeatureAttribute>().Any());

        var ungated = new List<string>();
        foreach (var controller in controllers.Where(c => !core.Contains(c) && !platform.Contains(c)))
        {
            var classKeys = controller.GetCustomAttributes<RequireFeatureAttribute>(inherit: true);
            foreach (var action in controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                var keys = classKeys.Concat(action.GetCustomAttributes<RequireFeatureAttribute>()).Select(a => a.Key).ToList();
                if (keys.Count == 0 || keys.Any(k => FeatureKeys.Find(k) is null))
                {
                    ungated.Add($"{controller.Name}.{action.Name}");
                }
            }
        }

        Assert.Empty(ungated);
        // The allow-list must not hide a controller that belongs to a feature.
        Assert.DoesNotContain(core, c => c.GetCustomAttributes<RequireFeatureAttribute>().Any());
    }
}
