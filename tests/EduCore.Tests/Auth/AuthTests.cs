using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Api.Controllers;
using EduCore.Infrastructure.Identity;
using EduCore.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Auth;

[Collection(ApiCollection.Name)]
public sealed class AuthTests(ApiFixture fixture)
{
    private const string Password = TestUsers.Password;

    private BrowserSession Browser(string host) => new(fixture.Factory, host);

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        using var json = JsonDocument.Parse(text);
        return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<string> WithoutTraceIdAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var fields = json.RootElement.EnumerateObject()
            .Where(p => p.Name != "traceId")
            .Select(p => $"{p.Name}={p.Value.GetRawText()}");
        return string.Join("|", fields);
    }

    private static async Task AssertInvalidCredentialsAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_credentials", await ProblemCodeAsync(response));
    }

    private async Task<BrowserSession> SignedInAsync(string host, string login)
    {
        var browser = Browser(host);
        using var response = await browser.LoginAsync(login, Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private async Task<ApplicationUser> CreateAlnoorEmployeeAsync(string email)
    {
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
        return TestUsers.Created(await accounts.CreateCentreUserAsync(
            fixture.Centres.Alnoor.Id, new NewUser("Extra Employee", email, null, Password, Roles.Employee)));
    }

    // ---- Signing in -------------------------------------------------------------------------

    [Theory]
    [InlineData("manager@alnoor.test")]
    [InlineData("  MANAGER@Alnoor.Test ")]
    [InlineData("01000000001")]
    [InlineData("+20 100 000 0001")]
    [InlineData("0020-100-000-0001")]
    [InlineData("٠١٠٠٠٠٠٠٠٠١")]
    public async Task Centre_user_signs_in_with_email_or_phone(string login)
    {
        using var browser = Browser("alnoor.test");
        using var response = await browser.LoginAsync(login, Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = await response.Content.ReadFromJsonAsync<CurrentUserResponse>();
        Assert.NotNull(user);
        Assert.Equal(fixture.Users.AlnoorManager.Id, user.Id);
        Assert.Equal([Roles.Manager], user.Roles);
        Assert.False(user.IsPlatformAdmin);

        using var me = await browser.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Session_reports_the_signed_in_user()
    {
        using var browser = await SignedInAsync("alnoor.test", "01000000002");

        using var response = await browser.GetAsync("/api/auth/session");
        var session = await response.Content.ReadFromJsonAsync<SessionResponse>();

        Assert.NotNull(session);
        Assert.True(session.Authenticated);
        Assert.Equal(fixture.Users.AlnoorEmployee.Id, session.User!.Id);
    }

    [Fact]
    public async Task Anonymous_session_is_not_authenticated()
    {
        using var browser = Browser("alnoor.test");
        using var response = await browser.GetAsync("/api/auth/session");
        var session = await response.Content.ReadFromJsonAsync<SessionResponse>();

        Assert.NotNull(session);
        Assert.False(session.Authenticated);
        Assert.Null(session.User);
        Assert.True(browser.Cookies.ContainsKey("XSRF-TOKEN"));
    }

    [Fact]
    public async Task Wrong_password_and_unknown_user_get_the_same_answer()
    {
        using var browser = Browser("alnoor.test");

        using var wrongPassword = await browser.LoginAsync("manager@alnoor.test", "Wrong-pass-999");
        using var unknownUser = await browser.LoginAsync("nobody@alnoor.test", Password);
        using var notAPhone = await browser.LoginAsync("not a phone", Password);

        await AssertInvalidCredentialsAsync(wrongPassword);
        await AssertInvalidCredentialsAsync(unknownUser);
        await AssertInvalidCredentialsAsync(notAPhone);
        Assert.Equal(await WithoutTraceIdAsync(wrongPassword), await WithoutTraceIdAsync(unknownUser));
    }

    [Theory]
    [InlineData("", Password)]
    [InlineData("manager@alnoor.test", "")]
    public async Task Empty_fields_are_rejected(string login, string password)
    {
        using var browser = Browser("alnoor.test");
        using var response = await browser.LoginAsync(login, password);
        await AssertInvalidCredentialsAsync(response);
    }

    // ---- Tenant isolation of accounts -------------------------------------------------------

    [Fact]
    public async Task Credentials_of_another_centre_do_not_work()
    {
        using var browser = Browser("mostakbal.test");
        using var response = await browser.LoginAsync("manager@alnoor.test", Password);
        await AssertInvalidCredentialsAsync(response);
    }

    [Fact]
    public async Task Same_phone_number_signs_in_to_each_centres_own_account()
    {
        using var alnoor = await SignedInAsync("alnoor.test", "01000000001");
        using var mostakbal = await SignedInAsync("mostakbal.test", "01000000001");

        var alnoorUser = await (await alnoor.GetAsync("/api/auth/me")).Content.ReadFromJsonAsync<CurrentUserResponse>();
        var mostakbalUser = await (await mostakbal.GetAsync("/api/auth/me")).Content.ReadFromJsonAsync<CurrentUserResponse>();

        Assert.Equal(fixture.Users.AlnoorManager.Id, alnoorUser!.Id);
        Assert.Equal(fixture.Users.MostakbalManager.Id, mostakbalUser!.Id);
    }

    [Fact]
    public async Task Sign_in_cookie_copied_to_another_centre_is_ignored()
    {
        using var browser = await SignedInAsync("alnoor.test", "manager@alnoor.test");

        browser.Host = "mostakbal.test";

        using var me = await browser.GetAsync("/api/auth/me");
        using var users = await browser.GetAsync("/api/users");
        using var session = await browser.GetAsync("/api/auth/session");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, users.StatusCode);
        Assert.False((await session.Content.ReadFromJsonAsync<SessionResponse>())!.Authenticated);
    }

    [Fact]
    public async Task Sign_in_cookie_works_on_every_domain_of_the_same_centre()
    {
        using var browser = await SignedInAsync("alnoor.test", "manager@alnoor.test");

        browser.Host = "alnoor-eg.test";

        using var me = await browser.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Suspended_centre_cannot_sign_in()
    {
        using var browser = Browser("suspended.test");
        using var response = await browser.PostAsync("/api/auth/login", new { login = "manager@suspended.test", password = Password });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("centre_suspended", await ProblemCodeAsync(response));
    }

    [Fact]
    public async Task Unknown_domain_cannot_sign_in()
    {
        using var browser = Browser("unknown.test");
        using var response = await browser.PostAsync("/api/auth/login", new { login = "manager@alnoor.test", password = Password });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- Platform administrators ------------------------------------------------------------

    [Fact]
    public async Task Platform_admin_signs_in_on_the_platform_host_only()
    {
        using var onPlatform = Browser(ApiFixture.PlatformHost);
        using var ok = await onPlatform.LoginAsync("admin@platform.test", Password);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.True((await ok.Content.ReadFromJsonAsync<CurrentUserResponse>())!.IsPlatformAdmin);

        using var onCentre = Browser("alnoor.test");
        using var rejected = await onCentre.LoginAsync("admin@platform.test", Password);
        await AssertInvalidCredentialsAsync(rejected);
    }

    [Fact]
    public async Task Centre_user_cannot_sign_in_on_the_platform_host()
    {
        using var browser = Browser(ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync("manager@alnoor.test", Password);
        await AssertInvalidCredentialsAsync(response);
    }

    [Fact]
    public async Task Platform_admin_cookie_is_ignored_on_a_centre_domain()
    {
        using var browser = await SignedInAsync(ApiFixture.PlatformHost, "admin@platform.test");

        browser.Host = "alnoor.test";

        using var me = await browser.GetAsync("/api/auth/me");
        using var users = await browser.GetAsync("/api/users");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, users.StatusCode);
    }

    [Fact]
    public async Task Platform_host_does_not_serve_centre_endpoints()
    {
        using var browser = await SignedInAsync(ApiFixture.PlatformHost, "admin@platform.test");

        using var centre = await browser.GetAsync("/api/centre");
        using var users = await browser.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.NotFound, centre.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, users.StatusCode);
    }

    // ---- Scenario 4: users cannot act outside their permissions ------------------------------

    [Fact]
    public async Task Anonymous_users_cannot_list_users()
    {
        using var browser = Browser("alnoor.test");
        using var response = await browser.GetAsync("/api/users");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Employee_cannot_list_users()
    {
        using var browser = await SignedInAsync("alnoor.test", "01000000002");
        using var response = await browser.GetAsync("/api/users");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Manager_lists_only_their_own_centres_users()
    {
        using var browser = await SignedInAsync("alnoor.test", "manager@alnoor.test");
        using var response = await browser.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var users = await response.Content.ReadFromJsonAsync<List<UserListItem>>();
        Assert.NotNull(users);

        var ids = users.Select(u => u.Id).ToHashSet();
        Assert.Contains(fixture.Users.AlnoorManager.Id, ids);
        Assert.Contains(fixture.Users.AlnoorEmployee.Id, ids);
        Assert.DoesNotContain(fixture.Users.MostakbalManager.Id, ids);
        Assert.DoesNotContain(fixture.Users.SuspendedManager.Id, ids);
        Assert.DoesNotContain(fixture.Users.PlatformAdmin.Id, ids);

        await using var db = fixture.CreateDbContext();
        var alnoorIds = await db.Users.Where(u => u.CentreId == fixture.Centres.Alnoor.Id).Select(u => u.Id).ToListAsync();
        Assert.Equal(alnoorIds.ToHashSet(), ids);
    }

    [Fact]
    public async Task Every_api_endpoint_requires_sign_in_unless_marked_public()
    {
        using var browser = Browser("alnoor.test");

        using var me = await browser.GetAsync("/api/auth/me");
        using var centre = await browser.GetAsync("/api/centre");
        using var health = await browser.GetAsync("/api/health");
        using var shell = await browser.GetAsync("/students");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal(HttpStatusCode.OK, centre.StatusCode);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.NotEqual(HttpStatusCode.Unauthorized, shell.StatusCode);
    }

    // ---- CSRF, sign-out, lockout, deactivation ------------------------------------------------

    [Fact]
    public async Task Sign_in_without_the_antiforgery_header_is_rejected()
    {
        using var browser = Browser("alnoor.test");
        await browser.StartAsync();
        browser.SendXsrfHeader = false;

        using var response = await browser.PostAsync("/api/auth/login", new { login = "manager@alnoor.test", password = Password });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(browser.Cookies.ContainsKey("EduCore.Auth"));
    }

    [Fact]
    public async Task Sign_out_without_the_antiforgery_header_is_rejected()
    {
        using var browser = await SignedInAsync("alnoor.test", "manager@alnoor.test");
        browser.SendXsrfHeader = false;

        using var response = await browser.PostAsync("/api/auth/logout");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var me = await browser.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Sign_out_ends_the_session()
    {
        using var browser = await SignedInAsync("alnoor.test", "manager@alnoor.test");

        using var logout = await browser.PostAsync("/api/auth/logout");
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);

        using var me = await browser.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Account_locks_after_five_failed_attempts()
    {
        var user = await CreateAlnoorEmployeeAsync("lockout@alnoor.test");
        using var browser = Browser("alnoor.test");

        for (var i = 0; i < 5; i++)
        {
            using var failed = await browser.LoginAsync(user.Email!, "Wrong-pass-999");
            await AssertInvalidCredentialsAsync(failed);
        }

        using var locked = await browser.LoginAsync(user.Email!, Password);
        await AssertInvalidCredentialsAsync(locked);
    }

    [Fact]
    public async Task Deactivated_user_cannot_sign_in()
    {
        var user = await CreateAlnoorEmployeeAsync("inactive@alnoor.test");
        await using (var db = fixture.CreateDbContext())
        {
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false));
        }

        using var browser = Browser("alnoor.test");
        using var response = await browser.LoginAsync(user.Email!, Password);
        await AssertInvalidCredentialsAsync(response);
    }

    [Fact]
    public async Task Sign_in_attempts_are_rate_limited()
    {
        await using var limited = fixture.Factory.WithWebHostBuilder(web => web.UseSetting("Security:LoginAttemptsPerMinute", "3"));
        using var browser = new BrowserSession(limited, "mostakbal.test");
        await browser.StartAsync();

        for (var i = 0; i < 3; i++)
        {
            using var allowed = await browser.PostAsync("/api/auth/login", new { login = "nobody@mostakbal.test", password = "x" });
            Assert.Equal(HttpStatusCode.Unauthorized, allowed.StatusCode);
        }

        using var throttled = await browser.PostAsync("/api/auth/login", new { login = "manager@mostakbal.test", password = Password });
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
    }

    // ---- Changing one's own password ----------------------------------------------------------

    private static async Task<string[]> FieldCodesAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
            ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
            : [];
    }

    [Fact]
    public async Task Users_change_their_password_keep_this_session_and_end_the_others()
    {
        var email = $"pw-{Guid.NewGuid():N}@alnoor.test";
        await CreateAlnoorEmployeeAsync(email);

        // Check the security stamp on every request, so ending other sessions is visible at once.
        await using var strict = fixture.Factory.WithWebHostBuilder(web => web.ConfigureServices(services =>
            services.Configure<Microsoft.AspNetCore.Identity.SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.Zero)));

        using var here = new BrowserSession(strict, "alnoor.test");
        using var other = new BrowserSession(strict, "alnoor.test");
        foreach (var browser in new[] { here, other })
        {
            using var login = await browser.LoginAsync(email, Password);
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        const string newPassword = "New-pass-456";
        using (var change = await here.PostAsync("/api/auth/password", new { currentPassword = Password, newPassword }))
        {
            Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        }

        using (var me = await here.GetAsync("/api/auth/me"))
        {
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        }

        using (var otherMe = await other.GetAsync("/api/auth/me"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, otherMe.StatusCode);
        }

        // Unsafe requests still pass the antiforgery check after the change.
        using (var again = await here.PostAsync("/api/auth/password", new { currentPassword = newPassword, newPassword = Password }))
        {
            Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        }

        using var fresh = Browser("alnoor.test");
        await AssertInvalidCredentialsAsync(await fresh.LoginAsync(email, newPassword));
        using var ok = await fresh.LoginAsync(email, Password);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Changing_a_password_checks_the_current_one_and_the_rules()
    {
        var email = $"pw-{Guid.NewGuid():N}@alnoor.test";
        await CreateAlnoorEmployeeAsync(email);
        using var browser = await SignedInAsync("alnoor.test", email);

        using (var wrong = await browser.PostAsync("/api/auth/password", new { currentPassword = "Wrong-pass-1", newPassword = "New-pass-456" }))
        {
            Assert.Equal(["wrong_password"], await FieldCodesAsync(wrong, "currentPassword"));
        }

        using (var weak = await browser.PostAsync("/api/auth/password", new { currentPassword = Password, newPassword = "short" }))
        {
            Assert.Equal(["weak_password"], await FieldCodesAsync(weak, "newPassword"));
        }

        using (var empty = await browser.PostAsync("/api/auth/password", new { currentPassword = "", newPassword = "" }))
        {
            var body = await empty.Content.ReadAsStringAsync();
            Assert.Contains("\"currentPassword\":[\"required\"]", body, StringComparison.Ordinal);
            Assert.Contains("\"newPassword\":[\"required\"]", body, StringComparison.Ordinal);
        }

        // Nothing changed: the old password still works.
        using var fresh = await SignedInAsync("alnoor.test", email);
    }

    [Fact]
    public async Task Signed_out_users_and_platform_admins_follow_the_same_rules()
    {
        using var anonymous = Browser("alnoor.test");
        await anonymous.StartAsync();
        using (var response = await anonymous.PostAsync("/api/auth/password", new { currentPassword = Password, newPassword = "New-pass-456" }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var admin = await SignedInAsync(ApiFixture.PlatformHost, "admin@platform.test");
        using var wrong = await admin.PostAsync("/api/auth/password", new { currentPassword = "Wrong-pass-1", newPassword = "New-pass-456" });
        Assert.Equal(["wrong_password"], await FieldCodesAsync(wrong, "currentPassword"));
    }
}
