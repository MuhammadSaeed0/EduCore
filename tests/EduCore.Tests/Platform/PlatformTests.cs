using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Centres;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Platform;

/// <summary>
/// Platform administration: only platform admins on platform hosts reach it, and what it changes
/// (centres, plans, status, domains, managers) takes effect on the next request to the centre.
/// Each test creates its own centre so the shared seeded centres stay untouched.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PlatformTests(ApiFixture fixture)
{
    private const string Centres = "/api/platform/centres";

    private sealed record CentreInfo(string Slug, string Name, string? PrimaryHostName, string[] Features);

    private sealed record Item(int Id, string Name);

    private async Task<BrowserSession> AdminAsync()
    {
        var browser = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync("admin@platform.test", TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private static string NewSlug() => "c" + Guid.NewGuid().ToString("N")[..12];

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

    private static async Task<string[]> ErrorCodesAsync(HttpResponseMessage response, HttpStatusCode expected, string field)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static async Task<CentreDetail> CreateCentreAsync(BrowserSession admin, string slug, int planId = Plan.BasicId) =>
        await ReadAsync<CentreDetail>(
            await admin.PostAsync(Centres, new { slug, name = "Centre " + slug, hostName = slug + ".test", planId }),
            HttpStatusCode.Created);

    private async Task<BrowserSession> CentreManagerAsync(BrowserSession admin, CentreDetail centre)
    {
        var email = $"manager@{centre.Slug}.test";
        await ReadAsync<ManagerView>(
            await admin.PostAsync($"{Centres}/{centre.Id}/managers",
                new { fullName = "New Manager", email, password = TestUsers.Password }),
            HttpStatusCode.Created);

        var browser = new BrowserSession(fixture.Factory, centre.Slug + ".test");
        using var response = await browser.LoginAsync(email, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    // ---- Who can reach platform administration --------------------------------------------

    [Theory]
    [InlineData("alnoor.test")]
    [InlineData("unknown.test")]
    public async Task Centre_and_unknown_hosts_do_not_know_platform_apis(string host)
    {
        using var anonymous = new BrowserSession(fixture.Factory, host);
        using var response = await anonymous.GetAsync(Centres);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task A_centre_manager_gets_404_not_403_for_platform_apis()
    {
        using var manager = new BrowserSession(fixture.Factory, "alnoor.test");
        using (var login = await manager.LoginAsync("manager@alnoor.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using var list = await manager.GetAsync(Centres);
        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);
        using var create = await manager.PostAsync(Centres, new { slug = NewSlug(), name = "x", hostName = "x.test" });
        Assert.Equal(HttpStatusCode.NotFound, create.StatusCode);
    }

    [Fact]
    public async Task Platform_apis_require_a_signed_in_platform_admin()
    {
        using var anonymous = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await anonymous.GetAsync(Centres);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task The_platform_site_tells_the_client_what_it_is()
    {
        using var anonymous = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        Assert.Equal("platform_site", await ProblemCodeAsync(await anonymous.GetAsync("/api/centre")));
    }

    [Fact]
    public async Task Admins_list_centres_and_plans()
    {
        using var admin = await AdminAsync();
        var centres = await ReadAsync<List<CentreSummary>>(await admin.GetAsync(Centres));
        var alnoor = Assert.Single(centres, c => c.Slug == "alnoor");
        Assert.Equal("full", alnoor.PlanCode);
        Assert.Equal("alnoor.test", alnoor.PrimaryHostName);
        Assert.Contains(centres, c => c.Slug == "suspended" && c.Status == CentreStatus.Suspended);

        var plans = await ReadAsync<List<PlanView>>(await admin.GetAsync("/api/platform/plans"));
        Assert.Equal(["basic", "full"], plans.Select(p => p.Code));

        using var missing = await admin.GetAsync($"{Centres}/999999");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    // ---- Creating a centre ----------------------------------------------------------------

    [Fact]
    public async Task A_new_centre_is_reachable_on_its_domain_with_its_plan_catalog_and_manager()
    {
        using var admin = await AdminAsync();
        var slug = NewSlug();
        var centre = await CreateCentreAsync(admin, slug, Plan.FullId);
        Assert.Equal("full", centre.PlanCode);
        var domain = Assert.Single(centre.Domains);
        Assert.Equal((slug + ".test", true), (domain.HostName, domain.IsPrimary));

        using var visitor = new BrowserSession(fixture.Factory, slug + ".test");
        var info = await ReadAsync<CentreInfo>(await visitor.GetAsync("/api/centre"));
        Assert.Equal(("Centre " + slug, slug + ".test"), (info.Name, info.PrimaryHostName));

        using var manager = await CentreManagerAsync(admin, centre);
        var grades = await ReadAsync<List<Item>>(await manager.GetAsync("/api/grades"));
        Assert.Equal(12, grades.Count);
        var features = await ReadAsync<CentreFeatures>(await manager.GetAsync("/api/features"));
        Assert.Equal("full", features.PlanCode);

        var detail = await ReadAsync<CentreDetail>(await admin.GetAsync($"{Centres}/{centre.Id}"));
        Assert.Equal("New Manager", Assert.Single(detail.Managers).FullName);
    }

    [Fact]
    public async Task A_new_centre_sees_none_of_the_other_centres_data()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, NewSlug());
        using var manager = await CentreManagerAsync(admin, centre);

        var students = await ReadAsync<JsonElement>(await manager.GetAsync("/api/students"));
        Assert.Equal(0, students.GetProperty("total").GetInt32());
        using var other = await manager.GetAsync($"/api/students/{fixture.Alnoor.StudentId}");
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    [Fact]
    public async Task Creating_a_centre_checks_its_values()
    {
        using var admin = await AdminAsync();

        Assert.Equal(["invalid_slug"], await ErrorCodesAsync(
            await admin.PostAsync(Centres, new { slug = "Bad Slug", name = "x", hostName = "ok.test" }), HttpStatusCode.BadRequest, "slug"));
        Assert.Equal(["required"], await ErrorCodesAsync(
            await admin.PostAsync(Centres, new { slug = NewSlug(), name = " ", hostName = "ok.test" }), HttpStatusCode.BadRequest, "name"));
        Assert.Equal(["invalid_host"], await ErrorCodesAsync(
            await admin.PostAsync(Centres, new { slug = NewSlug(), name = "x", hostName = "https://ok.test/path" }), HttpStatusCode.BadRequest, "hostName"));
        Assert.Equal(["invalid_host"], await ErrorCodesAsync(
            await admin.PostAsync(Centres, new { slug = NewSlug(), name = "x", hostName = "localhost" }), HttpStatusCode.BadRequest, "hostName"));
        Assert.Equal(["reserved"], await ErrorCodesAsync(
            await admin.PostAsync(Centres, new { slug = NewSlug(), name = "x", hostName = "ADMIN.test" }), HttpStatusCode.BadRequest, "hostName"));
        Assert.Equal(["not_found"], await ErrorCodesAsync(
            await admin.PostAsync(Centres, new { slug = NewSlug(), name = "x", hostName = "ok.test", planId = 99 }), HttpStatusCode.BadRequest, "planId"));
        Assert.Equal(["duplicate"], await ErrorCodesAsync(
            await admin.PostAsync(Centres, new { slug = "alnoor", name = "x", hostName = NewSlug() + ".test" }), HttpStatusCode.Conflict, "slug"));
        Assert.Equal(["duplicate"], await ErrorCodesAsync(
            await admin.PostAsync(Centres, new { slug = NewSlug(), name = "x", hostName = "Alnoor.TEST" }), HttpStatusCode.Conflict, "hostName"));
    }

    // ---- Status and plan ------------------------------------------------------------------

    [Fact]
    public async Task Suspending_a_centre_blocks_it_at_once_and_reactivating_restores_it()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, NewSlug());
        using var manager = await CentreManagerAsync(admin, centre);
        await ReadAsync<CentreInfo>(await manager.GetAsync("/api/centre"));

        var suspended = await ReadAsync<CentreDetail>(
            await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/status", new { status = CentreStatus.Suspended }));
        Assert.Equal(CentreStatus.Suspended, suspended.Status);
        // No waiting for the resolution cache: the change is visible on the next request.
        Assert.Equal("centre_suspended", await ProblemCodeAsync(await manager.GetAsync("/api/centre")));
        using (var students = await manager.GetAsync("/api/students"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, students.StatusCode);
        }

        await ReadAsync<CentreDetail>(
            await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/status", new { status = CentreStatus.Active }));
        await ReadAsync<CentreInfo>(await manager.GetAsync("/api/centre"));

        Assert.Equal(["out_of_range"], await ErrorCodesAsync(
            await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/status", new { status = 9 }), HttpStatusCode.BadRequest, "status"));
    }

    [Fact]
    public async Task Changing_the_plan_changes_what_the_centre_may_switch_on()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, NewSlug(), Plan.FullId);
        using var manager = await CentreManagerAsync(admin, centre);

        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, $"/api/features/{FeatureKeys.Exams}", new { enabled = true }));
        Assert.Contains(FeatureKeys.Exams, (await ReadAsync<CentreInfo>(await manager.GetAsync("/api/centre"))).Features);

        var basic = await ReadAsync<CentreDetail>(
            await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/plan", new { planId = Plan.BasicId }));
        Assert.Equal("basic", basic.PlanCode);
        Assert.DoesNotContain(FeatureKeys.Exams, (await ReadAsync<CentreInfo>(await manager.GetAsync("/api/centre"))).Features);
        using (var again = await manager.SendAsync(HttpMethod.Put, $"/api/features/{FeatureKeys.Exams}", new { enabled = true }))
        {
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        }

        // Back on the full plan, the centre's earlier choice applies again.
        await ReadAsync<CentreDetail>(
            await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/plan", new { planId = Plan.FullId }));
        Assert.Contains(FeatureKeys.Exams, (await ReadAsync<CentreInfo>(await manager.GetAsync("/api/centre"))).Features);

        Assert.Equal(["not_found"], await ErrorCodesAsync(
            await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/plan", new { planId = 99 }), HttpStatusCode.BadRequest, "planId"));
    }

    [Fact]
    public async Task Editing_a_centre_keeps_its_slug_and_shows_the_new_name_at_once()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, NewSlug());
        using var visitor = new BrowserSession(fixture.Factory, centre.Slug + ".test");
        await ReadAsync<CentreInfo>(await visitor.GetAsync("/api/centre"));

        var edited = await ReadAsync<CentreDetail>(await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}",
            new { slug = "ignored", name = "Renamed", phone = "01011112222", address = "Cairo" }));
        Assert.Equal((centre.Slug, "Renamed", "01011112222"), (edited.Slug, edited.Name, edited.Phone));
        Assert.Equal("Renamed", (await ReadAsync<CentreInfo>(await visitor.GetAsync("/api/centre"))).Name);
    }

    // ---- Domains (scenarios 8 and 9) ------------------------------------------------------

    [Fact]
    public async Task An_added_domain_reaches_the_same_centre_at_once()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, NewSlug());
        var second = "www." + centre.Slug + ".test";

        // Asked before it exists: remembered as unknown, which must not outlive the change.
        using var visitor = new BrowserSession(fixture.Factory, second);
        Assert.Equal("unknown_domain", await ProblemCodeAsync(await visitor.GetAsync("/api/centre")));

        var detail = await ReadAsync<CentreDetail>(await admin.PostAsync($"{Centres}/{centre.Id}/domains", new { hostName = second.ToUpperInvariant() }));
        Assert.Contains(detail.Domains, d => d.HostName == second && !d.IsPrimary);
        Assert.Equal(centre.Slug, (await ReadAsync<CentreInfo>(await visitor.GetAsync("/api/centre"))).Slug);

        Assert.Equal(["duplicate"], await ErrorCodesAsync(
            await admin.PostAsync($"{Centres}/{centre.Id}/domains", new { hostName = "mostakbal.test" }), HttpStatusCode.Conflict, "hostName"));
        Assert.Equal(["reserved"], await ErrorCodesAsync(
            await admin.PostAsync($"{Centres}/{centre.Id}/domains", new { hostName = ApiFixture.PlatformHost }), HttpStatusCode.BadRequest, "hostName"));
        using var missing = await admin.PostAsync($"{Centres}/999999/domains", new { hostName = NewSlug() + ".test" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task The_primary_domain_moves_in_one_step_and_cannot_be_removed()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, NewSlug());
        var first = centre.Domains.Single();
        var second = "other-" + centre.Slug + ".test";
        var added = await ReadAsync<CentreDetail>(await admin.PostAsync($"{Centres}/{centre.Id}/domains", new { hostName = second }));
        var secondId = added.Domains.Single(d => d.HostName == second).Id;

        Assert.Equal(["is_primary"], await ErrorCodesAsync(
            await admin.SendAsync(HttpMethod.Delete, $"{Centres}/{centre.Id}/domains/{first.Id}", null), HttpStatusCode.Conflict, "domain"));

        using var visitor = new BrowserSession(fixture.Factory, first.HostName);
        Assert.Equal(first.HostName, (await ReadAsync<CentreInfo>(await visitor.GetAsync("/api/centre"))).PrimaryHostName);

        var moved = await ReadAsync<CentreDetail>(
            await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/domains/{secondId}/primary", null));
        Assert.Equal(second, Assert.Single(moved.Domains, d => d.IsPrimary).HostName);
        Assert.Equal(second, (await ReadAsync<CentreInfo>(await visitor.GetAsync("/api/centre"))).PrimaryHostName);

        var removed = await ReadAsync<CentreDetail>(
            await admin.SendAsync(HttpMethod.Delete, $"{Centres}/{centre.Id}/domains/{first.Id}", null));
        Assert.Equal(second, Assert.Single(removed.Domains).HostName);
        Assert.Equal("unknown_domain", await ProblemCodeAsync(await visitor.GetAsync("/api/centre")));
    }

    [Fact]
    public async Task Domains_are_changed_only_through_their_own_centre()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, NewSlug());
        var alnoor = await ReadAsync<CentreDetail>(await admin.GetAsync($"{Centres}/{fixture.Centres.Alnoor.Id}"));
        var alnoorDomain = alnoor.Domains.First(d => !d.IsPrimary);

        using var remove = await admin.SendAsync(HttpMethod.Delete, $"{Centres}/{centre.Id}/domains/{alnoorDomain.Id}", null);
        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
        using var primary = await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/domains/{alnoorDomain.Id}/primary", null);
        Assert.Equal(HttpStatusCode.NotFound, primary.StatusCode);

        var unchanged = await ReadAsync<CentreDetail>(await admin.GetAsync($"{Centres}/{fixture.Centres.Alnoor.Id}"));
        Assert.Equal(alnoor.Domains, unchanged.Domains);
    }

    // ---- Managers -------------------------------------------------------------------------

    [Fact]
    public async Task Adding_a_manager_checks_the_account_within_that_centre()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, NewSlug());
        var path = $"{Centres}/{centre.Id}/managers";

        // The Alnoor manager's e-mail and phone are free in another centre.
        await ReadAsync<ManagerView>(await admin.PostAsync(path,
            new { fullName = "Manager", email = "manager@alnoor.test", phone = "01000000001", password = TestUsers.Password }),
            HttpStatusCode.Created);

        Assert.Equal(["duplicate"], await ErrorCodesAsync(await admin.PostAsync(path,
            new { fullName = "Other", email = "manager@alnoor.test", password = TestUsers.Password }), HttpStatusCode.BadRequest, "email"));
        Assert.Equal(["weak_password"], await ErrorCodesAsync(await admin.PostAsync(path,
            new { fullName = "Other", email = "other@x.test", password = "short" }), HttpStatusCode.BadRequest, "password"));
        Assert.Equal(["required"], await ErrorCodesAsync(await admin.PostAsync(path,
            new { fullName = "Other", password = TestUsers.Password }), HttpStatusCode.BadRequest, "email"));
        Assert.Equal(["required"], await ErrorCodesAsync(await admin.PostAsync(path,
            new { fullName = "Other", email = "other@x.test" }), HttpStatusCode.BadRequest, "password"));

        using var missing = await admin.PostAsync($"{Centres}/999999/managers",
            new { fullName = "Other", email = "other@x.test", password = TestUsers.Password });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    // ---- A centre's features, switched by the platform ----------------------------------------

    [Fact]
    public async Task Admins_see_and_switch_a_centres_features_within_its_plan()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, NewSlug(), Plan.FullId);
        using var manager = await CentreManagerAsync(admin, centre);

        var list = await ReadAsync<CentreFeatures>(await admin.GetAsync($"{Centres}/{centre.Id}/features"));
        Assert.Equal("full", list.PlanCode);
        var exams = list.Features.Single(f => f.Key == FeatureKeys.Exams);
        Assert.Equal((true, false), (exams.InPlan, exams.IsEnabled));

        var on = await ReadAsync<FeatureState>(
            await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/features/{FeatureKeys.Exams}", new { enabled = true }));
        Assert.True(on.IsEnabled);
        // The centre sees it on its next request.
        Assert.Contains(FeatureKeys.Exams, (await ReadAsync<CentreInfo>(await manager.GetAsync("/api/centre"))).Features);

        await ReadAsync<FeatureState>(
            await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/features/{FeatureKeys.Billing}", new { enabled = false }));
        Assert.DoesNotContain(FeatureKeys.Billing, (await ReadAsync<CentreInfo>(await manager.GetAsync("/api/centre"))).Features);

        // Recorded in the centre's trail as done by the platform.
        var trail = await ReadAsync<EduCore.Infrastructure.Students.PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=settings"));
        var entry = trail.Items.First(i => i.Action == AuditActions.FeatureSet);
        Assert.Equal((FeatureKeys.Billing, true), (entry.EntityRef, entry.ByPlatform));

        // Unknown feature or centre.
        using (var missing = await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/features/nope", new { enabled = true }))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        using (var missing = await admin.GetAsync($"{Centres}/999999/features"))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        using (var missing = await admin.SendAsync(HttpMethod.Put, $"{Centres}/999999/features/{FeatureKeys.Exams}", new { enabled = true }))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
    }

    [Fact]
    public async Task A_feature_outside_the_plan_cannot_be_switched_on_by_the_platform_either()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, NewSlug(), Plan.BasicId);
        Assert.Equal(["not_in_plan"], await ErrorCodesAsync(
            await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/features/{FeatureKeys.Exams}", new { enabled = true }),
            HttpStatusCode.Conflict, "key"));

        // A centre manager cannot reach these endpoints from the centre's domain.
        using var manager = await CentreManagerAsync(admin, centre);
        using var denied = await manager.GetAsync($"{Centres}/{centre.Id}/features");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }
}
