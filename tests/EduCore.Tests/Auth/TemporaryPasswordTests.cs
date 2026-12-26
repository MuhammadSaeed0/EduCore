using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Auth;

/// <summary>
/// Passwords given by someone else: a new account's and a reset one's. Whoever signs in with one
/// chooses their own before anything else, and only the right person may reset an account. Each
/// test makes its own centre and platform accounts, so the shared ones keep their passwords.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class TemporaryPasswordTests(ApiFixture fixture)
{
    private const string Given = "Given-pass-123";
    private const string Chosen = "My-own-pass-456";
    private const string MustChange = "must_change_password";
    private const string EmployeePhone = "01000000005";
    private const string Centres = "/api/platform/centres";
    private const string Accounts = "/api/platform/accounts";

    private sealed record Centre(int Id, string Host, int ManagerId, BrowserSession Manager) : IDisposable
    {
        public string ManagerEmail => $"manager@{Host}";

        public void Dispose() => Manager.Dispose();
    }

    private BrowserSession Browser(string host, WebApplicationFactory<Program>? factory = null) => new(factory ?? fixture.Factory, host);

    private async Task<BrowserSession> SignInAsync(string host, string login, string password, WebApplicationFactory<Program>? factory = null)
    {
        var browser = Browser(host, factory);
        using var response = await browser.LoginAsync(login, password);
        Assert.True(HttpStatusCode.OK == response.StatusCode, $"Sign-in as {login} failed: {response.StatusCode}");
        return browser;
    }

    private async Task<HttpStatusCode> SignInStatusAsync(string host, string login, string password)
    {
        using var browser = Browser(host);
        using var response = await browser.LoginAsync(login, password);
        return response.StatusCode;
    }

    private Task<BrowserSession> PlatformAsync(string email = "admin@platform.test") =>
        SignInAsync(ApiFixture.PlatformHost, email, TestUsers.Password);

    /// <summary>A centre whose first manager (its owner) has already chosen their own password.</summary>
    private async Task<Centre> CentreAsync()
    {
        using var admin = await PlatformAsync();
        var slug = "tp" + Guid.NewGuid().ToString("N")[..12];
        var host = slug + ".test";
        var id = (await JsonAsync(
            await admin.PostAsync(Centres, new { slug, name = "Centre " + slug, hostName = host, planId = Plan.FullId }),
            HttpStatusCode.Created)).GetProperty("id").GetInt32();
        var managerId = (await JsonAsync(
            await admin.PostAsync($"{Centres}/{id}/managers", new { fullName = "First Manager", email = $"manager@{host}", password = Given }),
            HttpStatusCode.Created)).GetProperty("id").GetInt32();
        await fixture.KeepPasswordsAsync(host);
        return new Centre(id, host, managerId, await SignInAsync(host, $"manager@{host}", Given));
    }

    private static async Task<int> AddStaffAsync(BrowserSession manager, string phone = EmployeePhone, string role = Roles.Employee) =>
        (await JsonAsync(
            await manager.PostAsync("/api/users", new { fullName = "Staff " + phone, phone, role, password = Given }),
            HttpStatusCode.Created)).GetProperty("id").GetInt32();

    private static async Task<(int Id, string Email)> AddPlatformAccountAsync(BrowserSession owner, string level)
    {
        var email = $"tp-{Guid.NewGuid().ToString("N")[..12]}@platform.test";
        var id = (await JsonAsync(
            await owner.PostAsync(Accounts, new { fullName = "Account " + level, email, password = TestUsers.Password, level }),
            HttpStatusCode.Created)).GetProperty("id").GetInt32();
        return (id, email);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.Clone();
        }
    }

    private static async Task AssertMustChangeAsync(HttpResponseMessage response) =>
        Assert.Equal(MustChange, (await JsonAsync(response, HttpStatusCode.Forbidden)).GetProperty("code").GetString());

    private static async Task<string[]> CodesAsync(HttpResponseMessage response, string field, HttpStatusCode expected) =>
        [.. (await JsonAsync(response, expected)).GetProperty("errors").GetProperty(field).EnumerateArray().Select(c => c.GetString()!)];

    /// <summary>Resets an account's password and returns the one the server made.</summary>
    private static async Task<string> ResetAsync(BrowserSession by, string path)
    {
        using var response = await by.PostAsync(path);
        Assert.True(HttpStatusCode.OK == response.StatusCode, $"Reset {path}: {response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        // Shown once: neither the browser nor anything between keeps it.
        Assert.True(response.Headers.CacheControl?.NoStore, "The temporary password may be cached.");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        // The password and nothing else.
        Assert.Equal(["password"], json.EnumerateObject().Select(p => p.Name));
        return json.GetProperty("password").GetString()!;
    }

    private static async Task<HttpStatusCode> StatusAsync(BrowserSession by, string path)
    {
        using var response = await by.PostAsync(path);
        return response.StatusCode;
    }

    private async Task<bool> MustChangeAsync(int userId)
    {
        await using var db = fixture.CreateDbContext();
        return await db.Users.Where(u => u.Id == userId).Select(u => u.MustChangePassword).SingleAsync();
    }

    /// <summary>Checks the security stamp on every request, so an ended session shows at once.</summary>
    private WebApplicationFactory<Program> Strict() => fixture.Factory.WithWebHostBuilder(web => web.ConfigureServices(services =>
        services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero)));

    // ---- Until they choose their own password ---------------------------------------------------

    [Fact]
    public async Task Someone_with_a_given_password_does_nothing_until_they_choose_their_own()
    {
        using var centre = await CentreAsync();
        var id = await AddStaffAsync(centre.Manager);
        Assert.True(await MustChangeAsync(id));

        using var employee = Browser(centre.Host);
        Assert.True((await JsonAsync(await employee.LoginAsync(EmployeePhone, Given))).GetProperty("mustChangePassword").GetBoolean());

        // Reads, changes and downloads alike.
        await AssertMustChangeAsync(await employee.GetAsync("/api/students"));
        await AssertMustChangeAsync(await employee.GetAsync("/api/auth/me"));
        await AssertMustChangeAsync(await employee.PostAsync("/api/students", new { fullName = "X" }));
        await AssertMustChangeAsync(await employee.PostAsync("/api/students/export", new { }));
        await AssertMustChangeAsync(await employee.SendAsync(HttpMethod.Delete, "/api/users/1", null));

        // What a visitor may see stays open: the site has to load to show the form.
        Assert.True((await JsonAsync(await employee.GetAsync("/api/auth/session"))).GetProperty("user").GetProperty("mustChangePassword").GetBoolean());
        await JsonAsync(await employee.GetAsync("/api/centre"));

        // The given password is not a password of their own, and a refused try changes nothing.
        Assert.Equal(["same_password"], await CodesAsync(
            await employee.PostAsync("/api/auth/password", new { currentPassword = Given, newPassword = Given }), "newPassword", HttpStatusCode.BadRequest));
        Assert.Equal(["weak_password"], await CodesAsync(
            await employee.PostAsync("/api/auth/password", new { currentPassword = Given, newPassword = "short" }), "newPassword", HttpStatusCode.BadRequest));
        Assert.Equal(["wrong_password"], await CodesAsync(
            await employee.PostAsync("/api/auth/password", new { currentPassword = "Wrong-pass-1", newPassword = "Wrong-pass-1" }), "currentPassword", HttpStatusCode.BadRequest));
        Assert.True(await MustChangeAsync(id));
        await AssertMustChangeAsync(await employee.GetAsync("/api/students"));

        using (var change = await employee.PostAsync("/api/auth/password", new { currentPassword = Given, newPassword = Chosen }))
        {
            Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        }

        // The same session carries on, and the next sign-in is an ordinary one.
        Assert.False(await MustChangeAsync(id));
        await JsonAsync(await employee.GetAsync("/api/students"));
        Assert.False((await JsonAsync(await employee.GetAsync("/api/auth/session"))).GetProperty("user").GetProperty("mustChangePassword").GetBoolean());
        using var again = Browser(centre.Host);
        Assert.False((await JsonAsync(await again.LoginAsync(EmployeePhone, Chosen))).GetProperty("mustChangePassword").GetBoolean());
        await JsonAsync(await again.GetAsync("/api/students"));
    }

    [Fact]
    public async Task Signing_out_works_before_choosing_a_password()
    {
        using var centre = await CentreAsync();
        await AddStaffAsync(centre.Manager);
        using var employee = await SignInAsync(centre.Host, EmployeePhone, Given);

        using var logout = await employee.PostAsync("/api/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.False((await JsonAsync(await employee.GetAsync("/api/auth/session"))).GetProperty("authenticated").GetBoolean());
    }

    [Fact]
    public void Changing_ones_own_password_is_the_only_signed_in_endpoint_left_open()
    {
        var open = fixture.Factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(s => s.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() is null
                && e.Metadata.GetMetadata<EduCore.Api.Auth.AllowTemporaryPasswordAttribute>() is not null)
            .Select(e => e.RoutePattern.RawText);
        Assert.Equal(["api/auth/password"], open);
    }

    [Fact]
    public async Task Every_kind_of_new_account_starts_with_a_password_to_change()
    {
        using var centre = await CentreAsync();
        using var owner = await PlatformAsync();

        // A centre's manager, made by the platform.
        var second = (await JsonAsync(
            await owner.PostAsync($"{Centres}/{centre.Id}/managers", new { fullName = "Second", email = $"second@{centre.Host}", password = Given }),
            HttpStatusCode.Created)).GetProperty("id").GetInt32();
        Assert.True(await MustChangeAsync(second));
        using (var manager = await SignInAsync(centre.Host, $"second@{centre.Host}", Given))
        {
            await AssertMustChangeAsync(await manager.GetAsync("/api/users"));
        }

        // A teacher's account.
        var teacherId = await AddTeacherAsync(centre);
        await JsonAsync(
            await centre.Manager.PostAsync($"/api/teachers/{teacherId}/account", new { phone = "01000000009", password = Given }), HttpStatusCode.Created);
        using (var teacher = await SignInAsync(centre.Host, "01000000009", Given))
        {
            await AssertMustChangeAsync(await teacher.GetAsync("/api/teacher/groups"));
        }

        // A platform account, a view-only one included: it may still change its own password.
        var (accountId, email) = await AddPlatformAccountAsync(owner, PlatformLevels.Viewer);
        Assert.True(await MustChangeAsync(accountId));
        using var viewer = await PlatformAsync(email);
        await AssertMustChangeAsync(await viewer.GetAsync(Centres));
        using (var change = await viewer.PostAsync("/api/auth/password", new { currentPassword = TestUsers.Password, newPassword = Chosen }))
        {
            Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        }

        await JsonAsync(await viewer.GetAsync(Centres));
    }

    private static async Task<int> AddTeacherAsync(Centre centre) =>
        (await JsonAsync(await centre.Manager.PostAsync("/api/teachers", new { fullName = "Teacher One" }), HttpStatusCode.Created))
            .GetProperty("id").GetInt32();

    // ---- Resetting ------------------------------------------------------------------------------

    [Fact]
    public async Task A_manager_resets_a_staff_password_and_the_old_sessions_end()
    {
        using var centre = await CentreAsync();
        var id = await AddStaffAsync(centre.Manager);
        await fixture.KeepPasswordsAsync(centre.Host);
        await using var strict = Strict();
        using var open = await SignInAsync(centre.Host, EmployeePhone, Given, strict);
        await JsonAsync(await open.GetAsync("/api/students"));

        var temporary = await ResetAsync(centre.Manager, $"/api/users/{id}/password");

        using (var ended = await open.GetAsync("/api/students"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, ended.StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, EmployeePhone, Given));
        using (var employee = await SignInAsync(centre.Host, EmployeePhone, temporary))
        {
            await AssertMustChangeAsync(await employee.GetAsync("/api/students"));
        }

        // Another reset makes another password, and the first one stops working.
        var next = await ResetAsync(centre.Manager, $"/api/users/{id}/password");
        Assert.NotEqual(temporary, next);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, EmployeePhone, temporary));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, EmployeePhone, next));

        await AssertAuditedAsync(centre.Id, AuditActions.StaffPasswordSet, id, temporary, next);
    }

    [Fact]
    public async Task A_reset_opens_an_account_locked_by_wrong_passwords()
    {
        using var centre = await CentreAsync();
        var id = await AddStaffAsync(centre.Manager);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, EmployeePhone, "Forgotten-1"));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, EmployeePhone, Given));

        var temporary = await ResetAsync(centre.Manager, $"/api/users/{id}/password");
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, EmployeePhone, temporary));
    }

    [Fact]
    public async Task A_reset_does_not_turn_a_stopped_account_on()
    {
        using var centre = await CentreAsync();
        var id = await AddStaffAsync(centre.Manager);
        await JsonAsync(await centre.Manager.SendAsync(HttpMethod.Put, $"/api/users/{id}/active", new { active = false }));

        var temporary = await ResetAsync(centre.Manager, $"/api/users/{id}/password");
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, EmployeePhone, temporary));
    }

    [Fact]
    public async Task A_manager_resets_a_teachers_password()
    {
        using var centre = await CentreAsync();
        var teacherId = await AddTeacherAsync(centre);
        var path = $"/api/teachers/{teacherId}/account";
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(centre.Manager, path + "/password"));
        await JsonAsync(await centre.Manager.PostAsync(path, new { phone = "01000000009", password = Given }), HttpStatusCode.Created);
        await fixture.KeepPasswordsAsync(centre.Host);

        var temporary = await ResetAsync(centre.Manager, path + "/password");
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, "01000000009", Given));
        using (var teacher = await SignInAsync(centre.Host, "01000000009", temporary))
        {
            await AssertMustChangeAsync(await teacher.GetAsync("/api/teacher/groups"));
        }

        await AssertAuditedAsync(centre.Id, AuditActions.TeacherAccountPasswordSet, teacherId, temporary);

        // Not through the staff page, and not by another centre's manager.
        using var other = await CentreAsync();
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(other.Manager, path + "/password"));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, "01000000009", temporary));
    }

    [Fact]
    public async Task The_platform_resets_a_centre_managers_password()
    {
        using var centre = await CentreAsync();
        var path = $"{Centres}/{centre.Id}/managers";

        // Operators run the centres, so they reset managers too; viewers change nothing.
        using var platformOperator = await PlatformAsync("operator@platform.test");
        var temporary = await ResetAsync(platformOperator, $"{path}/{centre.ManagerId}/password");
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(centre.Host, centre.ManagerEmail, Given));
        using (var manager = await SignInAsync(centre.Host, centre.ManagerEmail, temporary))
        {
            await AssertMustChangeAsync(await manager.GetAsync("/api/users"));
        }

        await AssertAuditedAsync(centre.Id, AuditActions.ManagerPasswordSet, centre.ManagerId, temporary);

        using var owner = await PlatformAsync();
        var (_, email) = await AddPlatformAccountAsync(owner, PlatformLevels.Viewer);
        await fixture.KeepPasswordsAsync(ApiFixture.PlatformHost);
        using (var viewer = await PlatformAsync(email))
        using (var refused = await viewer.PostAsync($"{path}/{centre.ManagerId}/password"))
        {
            Assert.Equal("read_only", (await JsonAsync(refused, HttpStatusCode.Forbidden)).GetProperty("code").GetString());
        }

        // Only a manager, and only through their own centre.
        foreach (var (centreId, userId) in new[]
        {
            (centre.Id, fixture.Users.AlnoorManager.Id),
            (fixture.Centres.Alnoor.Id, fixture.Users.AlnoorEmployee.Id),
            (centre.Id, fixture.Users.PlatformAdmin.Id),
            (999999, centre.ManagerId),
        })
        {
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(owner, $"{Centres}/{centreId}/managers/{userId}/password"));
        }

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(centre.Manager, $"{path}/{centre.ManagerId}/password"));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, centre.ManagerEmail, temporary));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync("alnoor.test", "manager@alnoor.test", TestUsers.Password));
    }

    [Fact]
    public async Task Staff_passwords_are_reset_only_by_those_who_may_change_the_account()
    {
        using var centre = await CentreAsync();
        var plain = await AddStaffAsync(centre.Manager, "01000000011", Roles.Manager);
        var otherPlain = await AddStaffAsync(centre.Manager, "01000000012", Roles.Manager);
        var employee = await AddStaffAsync(centre.Manager);
        await fixture.KeepPasswordsAsync(centre.Host);

        Assert.Equal(["self"], await CodesAsync(
            await centre.Manager.PostAsync($"/api/users/{centre.ManagerId}/password"), "id", HttpStatusCode.Conflict));

        // An ordinary manager resets employees, not other managers and not the owner.
        using (var manager = await SignInAsync(centre.Host, "01000000011", Given))
        {
            Assert.Equal(["not_master"], await CodesAsync(
                await manager.PostAsync($"/api/users/{otherPlain}/password"), "id", HttpStatusCode.Conflict));
            Assert.Equal(["is_owner"], await CodesAsync(
                await manager.PostAsync($"/api/users/{centre.ManagerId}/password"), "id", HttpStatusCode.Conflict));
            await ResetAsync(manager, $"/api/users/{employee}/password");
        }

        await fixture.KeepPasswordsAsync(centre.Host);
        await ResetAsync(centre.Manager, $"/api/users/{plain}/password");

        // An employee resets nobody; a centre's manager nobody outside the centre.
        using (var desk = await SignInAsync("alnoor.test", "01000000002", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(desk, $"/api/users/{fixture.Users.AlnoorEmployee.Id}/password"));
        }

        foreach (var outsider in new[] { fixture.Users.AlnoorEmployee.Id, fixture.Users.AlnoorManager.Id, fixture.Users.PlatformAdmin.Id, 999999 })
        {
            Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(centre.Manager, $"/api/users/{outsider}/password"));
        }

        using var anonymous = Browser(centre.Host);
        await anonymous.StartAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(anonymous, $"/api/users/{employee}/password"));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync("alnoor.test", "01000000002", TestUsers.Password));
    }

    [Fact]
    public async Task Platform_accounts_are_reset_by_those_with_full_access()
    {
        using var owner = await PlatformAsync();
        var (viewerId, viewerEmail) = await AddPlatformAccountAsync(owner, PlatformLevels.Viewer);
        var (fullId, fullEmail) = await AddPlatformAccountAsync(owner, PlatformLevels.Full);
        var (otherFullId, _) = await AddPlatformAccountAsync(owner, PlatformLevels.Full);
        await fixture.KeepPasswordsAsync(ApiFixture.PlatformHost);
        var ownerId = fixture.Users.PlatformAdmin.Id;

        using (var full = await PlatformAsync(fullEmail))
        {
            var temporary = await ResetAsync(full, $"{Accounts}/{viewerId}/password");
            Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(ApiFixture.PlatformHost, viewerEmail, TestUsers.Password));
            using var viewer = await SignInAsync(ApiFixture.PlatformHost, viewerEmail, temporary);
            await AssertMustChangeAsync(await viewer.GetAsync(Centres));
            await AssertAuditedAsync(null, AuditActions.AccountPasswordSet, viewerId, temporary);

            Assert.Equal(["not_owner"], await CodesAsync(await full.PostAsync($"{Accounts}/{otherFullId}/password"), "id", HttpStatusCode.Conflict));
            Assert.Equal(["is_owner"], await CodesAsync(await full.PostAsync($"{Accounts}/{ownerId}/password"), "id", HttpStatusCode.Conflict));
            Assert.Equal(["self"], await CodesAsync(await full.PostAsync($"{Accounts}/{fullId}/password"), "id", HttpStatusCode.Conflict));
        }

        await ResetAsync(owner, $"{Accounts}/{fullId}/password");
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(owner, $"{Accounts}/{fixture.Users.AlnoorManager.Id}/password"));
        using var platformOperator = await PlatformAsync("operator@platform.test");
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(platformOperator, $"{Accounts}/{viewerId}/password"));
    }

    [Fact]
    public async Task A_typed_password_no_longer_changes_an_existing_account()
    {
        using var centre = await CentreAsync();
        var id = await AddStaffAsync(centre.Manager);
        using (var typed = await centre.Manager.SendAsync(HttpMethod.Put, $"/api/users/{id}/password", new { password = "Typed-pass-789" }))
        {
            Assert.Equal(HttpStatusCode.NotFound, typed.StatusCode);
        }

        using var admin = await PlatformAsync();
        await JsonAsync(await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/managers/{centre.ManagerId}",
            new { fullName = "First Manager", email = centre.ManagerEmail, password = "Typed-pass-789" }));
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(centre.Host, centre.ManagerEmail, Given));
    }

    [Fact]
    public async Task Made_passwords_follow_the_rules_and_are_easy_to_read_out()
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
        var made = Enumerable.Range(0, 2000).Select(_ => TemporaryPassword.Generate().Password).ToList();

        Assert.Equal(made.Count, made.Distinct().Count());
        // Three groups of four, with none of the characters people mix up (0 o, 1 l i).
        Assert.All(made, p => Assert.Matches("^[a-hj-km-np-z2-9]{4}-[a-hj-km-np-z2-9]{4}-[a-hj-km-np-z2-9]{4}$", p));
        foreach (var password in made)
        {
            Assert.True(await accounts.IsPasswordAllowedAsync(new ApplicationUser(), password), password);
        }

        // Kept out of logs and messages that print the value.
        var one = TemporaryPassword.Generate();
        Assert.DoesNotContain(one.Password, one.ToString(), StringComparison.Ordinal);
    }

    /// <summary>The latest such entry names the account, and holds none of the passwords.</summary>
    private async Task AssertAuditedAsync(int? centreId, string action, int entityId, params string[] passwords)
    {
        var entityRef = entityId.ToString(CultureInfo.InvariantCulture);
        await using var db = fixture.CreateDbContext();
        var entries = await db.AuditEntries.IgnoreQueryFilters()
            .Where(e => e.CentreId == centreId && e.Action == action && e.EntityRef == entityRef)
            .ToListAsync();
        Assert.Equal(passwords.Length, entries.Count);
        foreach (var entry in entries)
        {
            Assert.Contains("fullName", entry.Details, StringComparison.Ordinal);
            Assert.All(passwords, p => Assert.DoesNotContain(p, entry.Details, StringComparison.Ordinal));
        }
    }
}
