using System.Globalization;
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
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EduCore.Tests.Auth;

/// <summary>
/// Staff accounts managed by the centre's managers. Each test creates its own centre, so the
/// shared centres' accounts stay as seeded.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class StaffTests(ApiFixture fixture)
{
    private const string Temporary = "Temp-pass-123";

    private sealed record Centre(int Id, string Host, BrowserSession Manager, int ManagerId);

    private async Task<Centre> CentreAsync()
    {
        using var admin = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using (var login = await admin.LoginAsync("admin@platform.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var slug = "s" + Guid.NewGuid().ToString("N")[..12];
        var host = slug + ".test";
        var detail = await ReadAsync<CentreDetail>(
            await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = host, planId = Plan.BasicId }),
            HttpStatusCode.Created);
        var manager = await ReadAsync<ManagerView>(
            await admin.PostAsync($"/api/platform/centres/{detail.Id}/managers", new { fullName = "First Manager", email = $"manager@{host}", password = TestUsers.Password }),
            HttpStatusCode.Created);
        return new Centre(detail.Id, host, await SignInAsync(host, $"manager@{host}", TestUsers.Password), manager.Id);
    }

    private async Task<BrowserSession> SignInAsync(string host, string login, string password)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, password);
        Assert.True(HttpStatusCode.OK == response.StatusCode, $"Sign-in as {login} failed: {response.StatusCode}");
        return browser;
    }

    private async Task<HttpStatusCode> SignInStatusAsync(string host, string login, string password)
    {
        using var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, password);
        return response.StatusCode;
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

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field, HttpStatusCode expected = HttpStatusCode.BadRequest)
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

    /// <summary>A view as one comparable value (its permissions are a list, compared by content).</summary>
    private static string Plain(StaffView view) =>
        $"{view.Id}|{view.FullName}|{view.Email}|{view.Phone}|{view.Role}|{view.IsActive}|{string.Join(',', view.Permissions)}";

    private static Task<HttpResponseMessage> AddAsync(
        BrowserSession manager, string? fullName = "Desk Employee", string? email = null, string? phone = "01000000005", string? role = Roles.Employee, string? password = Temporary) =>
        manager.PostAsync("/api/users", new { fullName, email, phone, role, password });

    [Fact]
    public async Task A_manager_adds_an_employee_who_signs_in_with_the_temporary_password()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        var added = await ReadAsync<StaffView>(await AddAsync(manager, fullName: "  Desk Employee  ", phone: "+20 100 000 0005"), HttpStatusCode.Created);
        Assert.Equal(("Desk Employee", "01000000005", Roles.Employee, true), (added.FullName, added.Phone, added.Role, added.IsActive));

        using var employee = await SignInAsync(centre.Host, "01000000005", Temporary);
        using (var forbidden = await employee.GetAsync("/api/users"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        // The new account belongs to this centre only.
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync("alnoor.test", "01000000005", Temporary));

        // Active accounts first, then by name.
        var list = await ReadAsync<List<StaffView>>(await manager.GetAsync("/api/users"));
        Assert.Equal([("Desk Employee", Roles.Employee), ("First Manager", Roles.Manager)], list.Select(u => (u.FullName, u.Role)));

        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=settings"));
        var entry = Assert.Single(trail.Items);
        Assert.Equal((AuditActions.StaffAdded, added.Id.ToString(CultureInfo.InvariantCulture), "First Manager"), (entry.Action, entry.EntityRef, entry.ActorName));
        using var details = JsonDocument.Parse(entry.Details!);
        Assert.Equal(("Desk Employee", Roles.Employee), (details.RootElement.GetProperty("fullName").GetString(), details.RootElement.GetProperty("role").GetString()));
        Assert.DoesNotContain(Temporary, entry.Details!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task New_accounts_are_checked()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        Assert.Contains(ErrorCodes.Required, await ErrorsAsync(await AddAsync(manager, fullName: " "), "fullName"));
        Assert.Contains(ErrorCodes.Required, await ErrorsAsync(await AddAsync(manager, role: null), "role"));
        Assert.Contains(ErrorCodes.OutOfRange, await ErrorsAsync(await AddAsync(manager, role: Roles.PlatformAdmin), "role"));
        Assert.Contains(ErrorCodes.OutOfRange, await ErrorsAsync(await AddAsync(manager, role: "manager"), "role"));
        Assert.Contains(ErrorCodes.Required, await ErrorsAsync(await AddAsync(manager, password: ""), "password"));
        Assert.Contains(ErrorCodes.WeakPassword, await ErrorsAsync(await AddAsync(manager, password: "short"), "password"));
        Assert.Contains(ErrorCodes.Required, await ErrorsAsync(await AddAsync(manager, phone: null), "email"));
        Assert.Contains(ErrorCodes.InvalidEmail, await ErrorsAsync(await AddAsync(manager, email: "not-an-email", phone: null), "email"));
        Assert.Contains(ErrorCodes.InvalidPhone, await ErrorsAsync(await AddAsync(manager, phone: "12"), "phone"));

        await ReadAsync<StaffView>(await AddAsync(manager), HttpStatusCode.Created);
        Assert.Contains(ErrorCodes.Duplicate, await ErrorsAsync(await AddAsync(manager, fullName: "Someone Else"), "phone"));
        Assert.Contains(ErrorCodes.Duplicate, await ErrorsAsync(await AddAsync(manager, email: $"MANAGER@{centre.Host}", phone: null), "email"));
        Assert.Equal(2, (await ReadAsync<List<StaffView>>(await manager.GetAsync("/api/users"))).Count);
    }

    [Fact]
    public async Task A_promoted_employee_becomes_a_manager_and_can_be_moved_back()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var added = await ReadAsync<StaffView>(await AddAsync(manager), HttpStatusCode.Created);

        var promoted = await ReadAsync<StaffView>(await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/role", new { role = Roles.Manager }));
        Assert.Equal(Roles.Manager, promoted.Role);
        using (var asManager = await SignInAsync(centre.Host, "01000000005", Temporary))
        {
            await ReadAsync<List<StaffView>>(await asManager.GetAsync("/api/users"));
        }

        var demoted = await ReadAsync<StaffView>(await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/role", new { role = Roles.Employee }));
        Assert.Equal(Roles.Employee, demoted.Role);
        using (var asEmployee = await SignInAsync(centre.Host, "01000000005", Temporary))
        using (var forbidden = await asEmployee.GetAsync("/api/users"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        // Setting the same role again changes nothing and records nothing.
        await ReadAsync<StaffView>(await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/role", new { role = Roles.Employee }));
        Assert.Contains(ErrorCodes.OutOfRange, await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/role", new { role = Roles.PlatformAdmin }), "role"));

        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=settings"));
        Assert.Equal([AuditActions.StaffRoleSet, AuditActions.StaffRoleSet, AuditActions.StaffAdded], trail.Items.Select(i => i.Action));
        using var details = JsonDocument.Parse(trail.Items[0].Details!);
        Assert.Equal((Roles.Manager, Roles.Employee), (details.RootElement.GetProperty("from").GetString(), details.RootElement.GetProperty("to").GetString()));
    }

    [Fact]
    public async Task A_deactivated_account_cannot_sign_in_until_reactivated()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var added = await ReadAsync<StaffView>(await AddAsync(manager), HttpStatusCode.Created);

        var off = await ReadAsync<StaffView>(await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/active", new { active = false }));
        Assert.False(off.IsActive);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, "01000000005", Temporary));
        // Inactive accounts are listed last.
        Assert.Equal(added.Id, (await ReadAsync<List<StaffView>>(await manager.GetAsync("/api/users")))[^1].Id);

        var on = await ReadAsync<StaffView>(await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/active", new { active = true }));
        Assert.True(on.IsActive);
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, "01000000005", Temporary));

        Assert.Contains(ErrorCodes.Required, await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/active", new { }), "active"));
        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=settings"));
        Assert.Equal([AuditActions.StaffReactivated, AuditActions.StaffDeactivated, AuditActions.StaffAdded], trail.Items.Select(i => i.Action));
    }

    [Fact]
    public async Task A_new_temporary_password_replaces_the_old_one()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var added = await ReadAsync<StaffView>(await AddAsync(manager), HttpStatusCode.Created);

        Assert.Contains(ErrorCodes.WeakPassword, await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/password", new { password = "short" }), "password"));
        Assert.Contains(ErrorCodes.Required, await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/password", new { password = "" }), "password"));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, "01000000005", Temporary));

        await ReadAsync<StaffView>(await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/password", new { password = "Another-pass-9" }));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, "01000000005", Temporary));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, "01000000005", "Another-pass-9"));

        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=settings"));
        Assert.Equal(AuditActions.StaffPasswordSet, trail.Items[0].Action);
        Assert.DoesNotContain("Another-pass-9", trail.Items[0].Details ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_account_is_edited_and_signs_in_with_the_new_details()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var added = await ReadAsync<StaffView>(await AddAsync(manager), HttpStatusCode.Created);
        Task<HttpResponseMessage> Edit(object body) => manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}", body);

        Assert.Contains(ErrorCodes.Required, await ErrorsAsync(await Edit(new { fullName = "Desk", email = "", phone = "" }), "email"));
        Assert.NotEmpty(await ErrorsAsync(await Edit(new { fullName = " ", phone = "01000000005" }), "fullName"));
        Assert.Contains(ErrorCodes.InvalidPhone, await ErrorsAsync(await Edit(new { fullName = "Desk", phone = "12" }), "phone"));
        Assert.Contains(ErrorCodes.Duplicate, await ErrorsAsync(await Edit(new { fullName = "Desk", email = $"MANAGER@{centre.Host}" }), "email"));

        var edited = await ReadAsync<StaffView>(await Edit(new { fullName = "  New Name ", email = $"desk@{centre.Host}", phone = "01000000008" }));
        Assert.Equal(new StaffView(added.Id, "New Name", $"desk@{centre.Host}", "01000000008", Roles.Employee, true, edited.Permissions), edited);
        Assert.Equal(StaffPermissions.Keys(StaffPermissions.FrontDesk), edited.Permissions);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, "01000000005", Temporary));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, "01000000008", Temporary));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, $"desk@{centre.Host}", Temporary));

        // Saving the same details again changes nothing and records nothing.
        await ReadAsync<StaffView>(await Edit(new { fullName = "New Name", email = $"desk@{centre.Host}", phone = "01000000008" }));
        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=settings"));
        Assert.Equal([AuditActions.StaffUpdated, AuditActions.StaffAdded], trail.Items.Select(i => i.Action));
        using var details = JsonDocument.Parse(trail.Items[0].Details!);
        Assert.Equal("New Name", details.RootElement.GetProperty("fullName").GetString());
        Assert.Equal(["fullName", "email", "phone"], details.RootElement.GetProperty("changed").EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task A_deleted_account_is_gone_and_its_phone_is_free_again()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var added = await ReadAsync<StaffView>(await AddAsync(manager), HttpStatusCode.Created);

        Assert.Equal(Plain(added), Plain(await ReadAsync<StaffView>(await manager.SendAsync(HttpMethod.Delete, $"/api/users/{added.Id}", null))));
        Assert.Equal(centre.ManagerId, Assert.Single(await ReadAsync<List<StaffView>>(await manager.GetAsync("/api/users"))).Id);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, "01000000005", Temporary));
        using (var again = await manager.SendAsync(HttpMethod.Delete, $"/api/users/{added.Id}", null))
        {
            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        }

        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=settings"));
        Assert.Equal([AuditActions.StaffRemoved, AuditActions.StaffAdded], trail.Items.Select(i => i.Action));
        Assert.Contains("Desk Employee", trail.Items[0].Details!, StringComparison.Ordinal);

        await ReadAsync<StaffView>(await AddAsync(manager, fullName: "Next Employee"), HttpStatusCode.Created);
    }

    [Fact]
    public async Task An_account_that_recorded_something_is_kept()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var added = await ReadAsync<StaffView>(await AddAsync(manager, role: Roles.Manager), HttpStatusCode.Created);
        using (var other = await SignInAsync(centre.Host, "01000000005", Temporary))
        using (var closed = await other.PostAsync("/api/books/2026-09/close", new { }))
        {
            Assert.True(closed.IsSuccessStatusCode, $"Closing a month: {closed.StatusCode}");
        }

        Assert.Equal([ErrorCodes.HasRecords], await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Delete, $"/api/users/{added.Id}", null), "id", HttpStatusCode.Conflict));

        Assert.Contains(Plain(added), (await ReadAsync<List<StaffView>>(await manager.GetAsync("/api/users"))).Select(Plain));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, "01000000005", Temporary));
        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=settings"));
        Assert.DoesNotContain(trail.Items, i => i.Action == AuditActions.StaffRemoved);
    }

    [Fact]
    public async Task Managers_change_other_accounts_of_their_own_centre_only()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var own = centre.ManagerId;

        foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Put, "/role", new { role = Roles.Employee }),
            (HttpMethod.Put, "/active", new { active = false }),
            (HttpMethod.Put, "/password", new { password = "Another-pass-9" }),
            (HttpMethod.Put, "", new { fullName = "Someone", phone = "01000000009" }),
            (HttpMethod.Delete, "", null),
        })
        {
            Assert.Contains("self", await ErrorsAsync(
                await manager.SendAsync(method, $"/api/users/{own}{path}", body), "id", HttpStatusCode.Conflict));

            // Another centre's account, or one that does not exist.
            using var other = await manager.SendAsync(method, $"/api/users/{fixture.Users.AlnoorEmployee.Id}{path}", body);
            Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
            using var platform = await manager.SendAsync(method, $"/api/users/{fixture.Users.PlatformAdmin.Id}{path}", body);
            Assert.Equal(HttpStatusCode.NotFound, platform.StatusCode);
        }

        // Nothing changed: the manager still signs in with the same password, as a manager.
        using var again = await SignInAsync(centre.Host, $"manager@{centre.Host}", TestUsers.Password);
        await ReadAsync<List<StaffView>>(await again.GetAsync("/api/users"));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync("alnoor.test", "01000000002", TestUsers.Password));
    }

    [Fact]
    public async Task Employees_cannot_manage_accounts()
    {
        using var employee = await SignInAsync("alnoor.test", "01000000002", TestUsers.Password);
        foreach (var response in new[]
        {
            await employee.GetAsync("/api/users"),
            await AddAsync(employee),
            await employee.SendAsync(HttpMethod.Put, $"/api/users/{fixture.Users.AlnoorManager.Id}/active", new { active = false }),
            await employee.SendAsync(HttpMethod.Put, $"/api/users/{fixture.Users.AlnoorManager.Id}", new { fullName = "Someone", phone = "01000000009" }),
            await employee.SendAsync(HttpMethod.Delete, $"/api/users/{fixture.Users.AlnoorManager.Id}", null),
        })
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            }
        }
    }

    [Fact]
    public async Task Two_managers_cannot_remove_each_other()
    {
        var centre = await CentreAsync();
        using var first = centre.Manager;
        var second = await ReadAsync<StaffView>(await AddAsync(first, role: Roles.Manager), HttpStatusCode.Created);

        // Both are signed in as managers; the first deactivates the second.
        using (var other = await SignInAsync(centre.Host, "01000000005", Temporary))
        {
            await ReadAsync<StaffView>(await first.SendAsync(HttpMethod.Put, $"/api/users/{second.Id}/active", new { active = false }));

            // The second one's session has not been checked again yet, but their change is refused.
            Assert.Equal([ErrorCodes.NotManager], await ErrorsAsync(
                await other.SendAsync(HttpMethod.Put, $"/api/users/{centre.ManagerId}/active", new { active = false }), "id", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.NotManager], await ErrorsAsync(
                await other.SendAsync(HttpMethod.Put, $"/api/users/{centre.ManagerId}/role", new { role = Roles.Employee }), "id", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.NotManager], await ErrorsAsync(
                await other.SendAsync(HttpMethod.Delete, $"/api/users/{centre.ManagerId}", null), "id", HttpStatusCode.Conflict));

            // Nor can they add themselves a new manager account to keep access.
            Assert.Equal([ErrorCodes.NotManager], await ErrorsAsync(
                await AddAsync(other, fullName: "Back Door", phone: "01000000006", role: Roles.Manager), "id", HttpStatusCode.Conflict));
        }

        // Same when the second one is demoted instead.
        await ReadAsync<StaffView>(await first.SendAsync(HttpMethod.Put, $"/api/users/{second.Id}/active", new { active = true }));
        using (var other = await SignInAsync(centre.Host, "01000000005", Temporary))
        {
            await ReadAsync<StaffView>(await first.SendAsync(HttpMethod.Put, $"/api/users/{second.Id}/role", new { role = Roles.Employee }));
            Assert.Equal([ErrorCodes.NotManager], await ErrorsAsync(
                await other.SendAsync(HttpMethod.Put, $"/api/users/{centre.ManagerId}/active", new { active = false }), "id", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.NotManager], await ErrorsAsync(
                await other.SendAsync(HttpMethod.Put, $"/api/users/{centre.ManagerId}/password", new { password = "Other-pass-456" }), "id", HttpStatusCode.Conflict));
        }

        // The first manager is untouched, and no account was added.
        var list = await ReadAsync<List<StaffView>>(await first.GetAsync("/api/users"));
        Assert.Equal(2, list.Count);
        Assert.Contains(list, u => u.Id == centre.ManagerId && u.IsActive && u.Role == Roles.Manager);
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, $"manager@{centre.Host}", TestUsers.Password));
    }

    [Fact]
    public async Task Staff_changes_in_a_centre_wait_for_each_other()
    {
        var centre = await CentreAsync();
        centre.Manager.Dispose();
        await using var app = fixture.Factory.WithWebHostBuilder(web => web.UseSetting("Locks:TimeoutMilliseconds", "200"));
        using var manager = new BrowserSession(app, centre.Host);
        using (var login = await manager.LoginAsync($"manager@{centre.Host}", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var added = await ReadAsync<StaffView>(await AddAsync(manager), HttpStatusCode.Created);
        // Another change in flight: this one waits, then gives up as busy.
        foreach (var exclusive in new[] { true, false })
        {
            await using (await HeldLock.TakeAsync(fixture, centre.Id, CentreLocks.Staff, exclusive))
            {
                Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(
                    await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/active", new { active = false }), "id", HttpStatusCode.Conflict));
                Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(
                    await AddAsync(manager, fullName: "Second Desk", phone: "01000000007"), "id", HttpStatusCode.Conflict));
            }
        }

        var list = await ReadAsync<List<StaffView>>(await manager.GetAsync("/api/users"));
        Assert.Equal(2, list.Count);
        Assert.True(list.Single(u => u.Id == added.Id).IsActive);
        var off = await ReadAsync<StaffView>(await manager.SendAsync(HttpMethod.Put, $"/api/users/{added.Id}/active", new { active = false }));
        Assert.False(off.IsActive);
    }
}
