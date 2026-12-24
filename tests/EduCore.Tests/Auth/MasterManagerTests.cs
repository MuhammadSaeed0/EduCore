using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Auth;

/// <summary>
/// The centre's owner (its first manager), master managers and job titles. Each test creates its
/// own centre.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class MasterManagerTests(ApiFixture fixture)
{
    private const string Temporary = "Temp-pass-123";
    private static readonly string[] AccountantKeys = ["payments", "expenses", "finance_reports"];
    private static readonly string[] ChangedKeys = ["payments", "audit_log"];
    private static readonly string[] AttendanceKeys = ["attendance"];
    private static readonly string[] UnknownKeys = ["fly"];

    private sealed record Centre(int Id, string Host, BrowserSession Owner, int OwnerId);

    private sealed record Session(bool Authenticated, Me? User);

    private sealed record Me(int Id, string FullName, IReadOnlyList<string> Roles, IReadOnlyList<string> Permissions, string? ManagerLevel);

    private BrowserSession PlatformAdmin()
    {
        var admin = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var login = admin.LoginAsync("admin@platform.test", TestUsers.Password).GetAwaiter().GetResult();
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return admin;
    }

    private async Task<Centre> CentreAsync()
    {
        using var admin = PlatformAdmin();
        var slug = "m" + Guid.NewGuid().ToString("N")[..12];
        var host = slug + ".test";
        var detail = await ReadAsync<CentreDetail>(
            await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = host, planId = Plan.BasicId }),
            HttpStatusCode.Created);
        var owner = await ReadAsync<ManagerView>(
            await admin.PostAsync($"/api/platform/centres/{detail.Id}/managers", new { fullName = "Owner", email = $"owner@{host}", password = TestUsers.Password }),
            HttpStatusCode.Created);
        Assert.True(owner.IsOwner);
        return new Centre(detail.Id, host, await SignInAsync(host, $"owner@{host}", TestUsers.Password), owner.Id);
    }

    private async Task<BrowserSession> SignInAsync(string host, string login, string password)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, password);
        Assert.True(HttpStatusCode.OK == response.StatusCode, $"Sign-in as {login} failed: {response.StatusCode}");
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

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field, HttpStatusCode expected)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? [.. codes.EnumerateArray().Select(c => c.GetString()!)]
                : [];
        }
    }

    private static Task<HttpResponseMessage> AddAsync(BrowserSession manager, string phone, string role, string fullName = "Someone", int? titleId = null) =>
        manager.PostAsync("/api/users", new { fullName, phone, role, password = Temporary, titleId });

    private static Task<string[]> ConflictAsync(Task<HttpResponseMessage> response, string field = "id") =>
        response.ContinueWith(r => ErrorsAsync(r.Result, field, HttpStatusCode.Conflict)).Unwrap();

    [Fact]
    public async Task The_first_manager_is_the_owner_and_only_masters_run_the_managers()
    {
        var centre = await CentreAsync();
        using var owner = centre.Owner;
        var me = await ReadAsync<Session>(await owner.GetAsync("/api/auth/session"));
        Assert.Equal("owner", me.User!.ManagerLevel);

        // The owner adds a manager; that manager is an ordinary one.
        var manager = await ReadAsync<StaffView>(await AddAsync(owner, "01000000011", Roles.Manager, "Plain Manager"), HttpStatusCode.Created);
        Assert.Equal("manager", manager.Level);
        var employee = await ReadAsync<StaffView>(await AddAsync(owner, "01000000012", Roles.Employee, "Desk"), HttpStatusCode.Created);
        Assert.Null(employee.Level);

        using var plain = await SignInAsync(centre.Host, "01000000011", Temporary);
        Assert.Equal("manager", (await ReadAsync<Session>(await plain.GetAsync("/api/auth/session"))).User!.ManagerLevel);

        // An ordinary manager runs the employees...
        var second = await ReadAsync<StaffView>(await AddAsync(plain, "01000000013", Roles.Employee, "Desk Two"), HttpStatusCode.Created);
        await ReadAsync<StaffView>(await plain.SendAsync(HttpMethod.Put, $"/api/users/{employee.Id}/active", new { active = false }));
        await ReadAsync<StaffView>(await plain.SendAsync(HttpMethod.Put, $"/api/users/{employee.Id}/active", new { active = true }));

        // ...but adds no manager, makes no employee a manager, and changes neither the owner nor another manager.
        Assert.Equal([ErrorCodes.NotMaster], await ConflictAsync(AddAsync(plain, "01000000014", Roles.Manager), "role"));
        Assert.Equal([ErrorCodes.NotMaster], await ConflictAsync(
            plain.SendAsync(HttpMethod.Put, $"/api/users/{second.Id}/role", new { role = Roles.Manager }), "role"));
        Assert.Equal([ErrorCodes.IsOwner], await ConflictAsync(
            plain.SendAsync(HttpMethod.Put, $"/api/users/{centre.OwnerId}/active", new { active = false })));
        var other = await ReadAsync<StaffView>(await AddAsync(owner, "01000000015", Roles.Manager, "Other Manager"), HttpStatusCode.Created);
        Assert.Equal([ErrorCodes.NotMaster], await ConflictAsync(
            plain.SendAsync(HttpMethod.Put, $"/api/users/{other.Id}/password", new { password = "Other-pass-456" })));
        Assert.Equal([ErrorCodes.NotMaster], await ConflictAsync(plain.SendAsync(HttpMethod.Delete, $"/api/users/{other.Id}", null)));
    }

    [Fact]
    public async Task The_owner_makes_master_managers_who_cannot_touch_the_owner()
    {
        var centre = await CentreAsync();
        using var owner = centre.Owner;
        var made = await ReadAsync<StaffView>(await AddAsync(owner, "01000000021", Roles.Manager, "Made Master"), HttpStatusCode.Created);
        var plainManager = await ReadAsync<StaffView>(await AddAsync(owner, "01000000022", Roles.Manager, "Plain"), HttpStatusCode.Created);
        var otherMaster = await ReadAsync<StaffView>(await AddAsync(owner, "01000000023", Roles.Manager, "Other Master"), HttpStatusCode.Created);

        var master = await ReadAsync<StaffView>(await owner.SendAsync(HttpMethod.Put, $"/api/users/{made.Id}/master", new { master = true }));
        Assert.Equal("master", master.Level);
        await ReadAsync<StaffView>(await owner.SendAsync(HttpMethod.Put, $"/api/users/{otherMaster.Id}/master", new { master = true }));

        using var session = await SignInAsync(centre.Host, "01000000021", Temporary);
        Assert.Equal("master", (await ReadAsync<Session>(await session.GetAsync("/api/auth/session"))).User!.ManagerLevel);

        // A master adds managers and changes ordinary ones.
        var added = await ReadAsync<StaffView>(await AddAsync(session, "01000000024", Roles.Manager, "By Master"), HttpStatusCode.Created);
        Assert.Equal("manager", added.Level);
        await ReadAsync<StaffView>(await session.SendAsync(HttpMethod.Put, $"/api/users/{plainManager.Id}/role", new { role = Roles.Employee }));

        // But not the owner, not another master, and makes nobody a master.
        Assert.Equal([ErrorCodes.IsOwner], await ConflictAsync(
            session.SendAsync(HttpMethod.Put, $"/api/users/{centre.OwnerId}/role", new { role = Roles.Employee })));
        Assert.Equal([ErrorCodes.IsOwner], await ConflictAsync(session.SendAsync(HttpMethod.Delete, $"/api/users/{centre.OwnerId}", null)));
        Assert.Equal([ErrorCodes.NotOwner], await ConflictAsync(
            session.SendAsync(HttpMethod.Put, $"/api/users/{otherMaster.Id}/active", new { active = false })));
        Assert.Equal([ErrorCodes.NotOwner], await ConflictAsync(
            session.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/master", new { master = true })));

        // An employee is never a master.
        var desk = await ReadAsync<StaffView>(await AddAsync(owner, "01000000025", Roles.Employee), HttpStatusCode.Created);
        Assert.Equal([ErrorCodes.IsEmployee], await ConflictAsync(
            owner.SendAsync(HttpMethod.Put, $"/api/users/{desk.Id}/master", new { master = true })));

        // The owner takes the master back; the change is in the trail.
        var back = await ReadAsync<StaffView>(await owner.SendAsync(HttpMethod.Put, $"/api/users/{made.Id}/master", new { master = false }));
        Assert.Equal("manager", back.Level);
        Assert.Equal([ErrorCodes.NotMaster], await ConflictAsync(AddAsync(session, "01000000026", Roles.Manager), "role"));
        var trail = await ReadAsync<PagedResult<AuditItem>>(await owner.GetAsync("/api/audit?area=settings"));
        Assert.Equal(3, trail.Items.Count(i => i.Action == AuditActions.StaffMasterSet));
    }

    [Fact]
    public async Task Job_titles_give_their_employees_their_permissions()
    {
        var centre = await CentreAsync();
        using var owner = centre.Owner;

        // Any manager runs the titles.
        await ReadAsync<StaffView>(await AddAsync(owner, "01000000031", Roles.Manager, "Plain"), HttpStatusCode.Created);
        using var manager = await SignInAsync(centre.Host, "01000000031", Temporary);
        var accountant = await ReadAsync<StaffTitleView>(
            await manager.PostAsync("/api/staff-titles", new { name = "  محاسب  ", permissions = AccountantKeys }),
            HttpStatusCode.Created);
        Assert.Equal(("محاسب", 0), (accountant.Name, accountant.Members));
        Assert.Equal(["required"], await ErrorsAsync(
            await manager.PostAsync("/api/staff-titles", new { name = " ", permissions = Array.Empty<string>() }), "name", HttpStatusCode.BadRequest));
        Assert.Equal([ErrorCodes.Duplicate], await ErrorsAsync(
            await manager.PostAsync("/api/staff-titles", new { name = "محاسب", permissions = Array.Empty<string>() }), "name", HttpStatusCode.BadRequest));
        Assert.Equal([ErrorCodes.OutOfRange], await ErrorsAsync(
            await manager.PostAsync("/api/staff-titles", new { name = "x", permissions = UnknownKeys }), "permissions", HttpStatusCode.BadRequest));

        // An employee added with the title has its permissions.
        var employee = await ReadAsync<StaffView>(
            await AddAsync(manager, "01000000032", Roles.Employee, "Accountant", accountant.Id), HttpStatusCode.Created);
        Assert.Equal((accountant.Id, "محاسب"), (employee.TitleId, employee.TitleName));
        Assert.Equal(["payments", "expenses", "finance_reports"], employee.Permissions);
        using var person = await SignInAsync(centre.Host, "01000000032", Temporary);

        // Changing the title changes them, at the next request.
        var changed = await ReadAsync<StaffTitleView>(await manager.SendAsync(
            HttpMethod.Put, $"/api/staff-titles/{accountant.Id}", new { name = "المحاسب", permissions = ChangedKeys }));
        Assert.Equal(1, changed.Members);
        var now = await ReadAsync<Session>(await person.GetAsync("/api/auth/session"));
        Assert.Equal(["payments", "audit_log"], now.User!.Permissions);

        // Permissions of their own take the title off.
        var own = await ReadAsync<StaffView>(await manager.SendAsync(
            HttpMethod.Put, $"/api/users/{employee.Id}/permissions", new { permissions = AttendanceKeys }));
        Assert.Null(own.TitleId);
        var again = await ReadAsync<StaffView>(await manager.SendAsync(HttpMethod.Put, $"/api/users/{employee.Id}/title", new { titleId = accountant.Id }));
        Assert.Equal(["payments", "audit_log"], again.Permissions);

        // Removing the title keeps what the employee had.
        await ReadAsync<StaffTitleView>(await manager.SendAsync(HttpMethod.Delete, $"/api/staff-titles/{accountant.Id}", null));
        var list = await ReadAsync<List<StaffView>>(await manager.GetAsync("/api/users"));
        var kept = list.Single(u => u.Id == employee.Id);
        Assert.Null(kept.TitleId);
        Assert.Equal(["payments", "audit_log"], kept.Permissions);
        Assert.Empty(await ReadAsync<List<StaffTitleView>>(await manager.GetAsync("/api/staff-titles")));

        // A title that is gone cannot be given.
        Assert.Equal([ErrorCodes.NotFound], await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/users/{employee.Id}/title", new { titleId = accountant.Id }), "titleId", HttpStatusCode.BadRequest));
        using var employeeSession = await SignInAsync(centre.Host, "01000000032", Temporary);
        using (var forbidden = await employeeSession.GetAsync("/api/staff-titles"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
    }

    [Fact]
    public async Task The_platform_hands_the_centre_to_another_owner()
    {
        var centre = await CentreAsync();
        using var owner = centre.Owner;
        var next = await ReadAsync<StaffView>(await AddAsync(owner, "01000000041", Roles.Manager, "Next Owner"), HttpStatusCode.Created);

        using var admin = PlatformAdmin();
        var detail = await ReadAsync<CentreDetail>(
            await admin.SendAsync(HttpMethod.Put, $"/api/platform/centres/{centre.Id}/managers/{next.Id}/owner", null));
        Assert.Equal([(centre.OwnerId, false), (next.Id, true)], detail.Managers.OrderBy(m => m.Id).Select(m => (m.Id, m.IsOwner)));

        // The previous owner stays a master; the new one cannot be changed by them.
        var list = await ReadAsync<List<StaffView>>(await owner.GetAsync("/api/users"));
        Assert.Equal(["master", "owner"], list.OrderBy(u => u.Id).Select(u => u.Level));
        Assert.Equal([ErrorCodes.IsOwner], await ConflictAsync(
            owner.SendAsync(HttpMethod.Put, $"/api/users/{next.Id}/active", new { active = false })));
    }
}
