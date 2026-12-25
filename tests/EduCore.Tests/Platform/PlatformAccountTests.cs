using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Platform;

/// <summary>
/// The platform's own accounts: the owner and the full accounts add and run them, each level gets
/// what it should, and a view-only account changes nothing whatever endpoint it tries. Every test
/// adds its own accounts (unique e-mails), so the shared admin and operator stay as they are.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PlatformAccountTests(ApiFixture fixture)
{
    private const string Accounts = "/api/platform/accounts";
    private const string Centres = "/api/platform/centres";

    private sealed record Me(int Id, string FullName, IReadOnlyList<string> Roles, bool IsPlatformAdmin, string? PlatformLevel);

    private sealed record Session(bool Authenticated, Me? User);

    private async Task<BrowserSession> SignInAsync(string email, string password = TestUsers.Password)
    {
        var browser = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync(email, password);
        Assert.True(HttpStatusCode.OK == response.StatusCode, $"Sign-in as {email} failed: {response.StatusCode}");
        return browser;
    }

    private Task<BrowserSession> OwnerAsync() => SignInAsync("admin@platform.test");

    private async Task<HttpStatusCode> SignInStatusAsync(string email, string password = TestUsers.Password)
    {
        using var browser = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync(email, password);
        return response.StatusCode;
    }

    private static string NewEmail(string level) => $"{level}-{Guid.NewGuid().ToString("N")[..12]}@platform.test";

    private static async Task<PlatformAccountView> AddAsync(BrowserSession by, string level, string? email = null) =>
        await ReadAsync<PlatformAccountView>(
            await by.PostAsync(Accounts, new { fullName = "Account " + level, email = email ?? NewEmail(level), password = TestUsers.Password, level }),
            HttpStatusCode.Created);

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

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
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
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    // ---- Levels --------------------------------------------------------------------------------

    [Fact]
    public async Task The_owner_adds_each_level_and_each_signs_in_with_what_it_was_given()
    {
        using var owner = await OwnerAsync();
        var ownerMe = await ReadAsync<Me>(await owner.GetAsync("/api/auth/me"));
        Assert.Equal(PlatformLevels.Owner, ownerMe.PlatformLevel);

        var expectedRoles = new Dictionary<string, string[]>
        {
            [PlatformLevels.Full] = [Roles.PlatformAdmin, Roles.PlatformSuperAdmin],
            [PlatformLevels.Centres] = [Roles.PlatformAdmin],
            [PlatformLevels.Viewer] = [Roles.PlatformAdmin, Roles.PlatformViewer],
        };
        foreach (var (level, roles) in expectedRoles)
        {
            var email = NewEmail(level);
            var added = await AddAsync(owner, level, email);
            Assert.Equal((level, true, email), (added.Level, added.IsActive, added.Email));

            using var person = await SignInAsync(email);
            var session = await ReadAsync<Session>(await person.GetAsync("/api/auth/session"));
            Assert.True(session.Authenticated);
            Assert.Equal((added.Id, true, level), (session.User!.Id, session.User.IsPlatformAdmin, session.User.PlatformLevel));
            Assert.Equal(roles.Order(StringComparer.Ordinal), session.User.Roles.Order(StringComparer.Ordinal));
        }

        var list = await ReadAsync<List<PlatformAccountView>>(await owner.GetAsync(Accounts));
        Assert.Equal(PlatformLevels.Owner, list.Single(a => a.Id == ownerMe.Id).Level);
        Assert.Equal(PlatformLevels.Centres, list.Single(a => a.Email == "operator@platform.test").Level);
        // The owner comes first.
        Assert.Equal(ownerMe.Id, list[0].Id);
    }

    [Fact]
    public async Task A_new_account_is_recorded_in_the_platforms_trail()
    {
        using var owner = await OwnerAsync();
        var added = await AddAsync(owner, PlatformLevels.Viewer);

        var entityRef = added.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await using var db = fixture.CreateDbContext();
        var entry = await db.AuditEntries.IgnoreQueryFilters()
            .SingleAsync(e => e.Action == AuditActions.AccountAdded && e.EntityRef == entityRef);
        Assert.Null(entry.CentreId);
        Assert.True(entry.ByPlatform);
        Assert.Contains("viewer", entry.Details, StringComparison.Ordinal);
        Assert.DoesNotContain(TestUsers.Password, entry.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_accounts_with_full_access_open_the_accounts_page()
    {
        using var owner = await OwnerAsync();
        var viewer = await AddAsync(owner, PlatformLevels.Viewer);
        var full = await AddAsync(owner, PlatformLevels.Full);

        using (var operatorSession = await SignInAsync("operator@platform.test"))
        {
            using var list = await operatorSession.GetAsync(Accounts);
            Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
            using var add = await operatorSession.PostAsync(Accounts, new { fullName = "X", email = NewEmail("x"), password = TestUsers.Password, level = "viewer" });
            Assert.Equal(HttpStatusCode.Forbidden, add.StatusCode);
        }

        using (var viewerSession = await SignInAsync(viewer.Email!))
        {
            using var list = await viewerSession.GetAsync(Accounts);
            Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        }

        using var fullSession = await SignInAsync(full.Email!);
        Assert.NotEmpty(await ReadAsync<List<PlatformAccountView>>(await fullSession.GetAsync(Accounts)));

        // A centre's manager does not even learn the page exists.
        using var manager = new BrowserSession(fixture.Factory, "alnoor.test");
        using (var login = await manager.LoginAsync("manager@alnoor.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using var fromCentre = await manager.GetAsync(Accounts);
        Assert.Equal(HttpStatusCode.NotFound, fromCentre.StatusCode);
    }

    // ---- View-only accounts --------------------------------------------------------------------

    [Fact]
    public async Task A_viewer_sees_the_platform_and_every_change_it_tries_is_refused()
    {
        using var owner = await OwnerAsync();
        var slug = "v" + Guid.NewGuid().ToString("N")[..12];
        var centre = await ReadAsync<CentreDetail>(
            await owner.PostAsync(Centres, new { slug, name = "Centre " + slug, hostName = slug + ".test", planId = Plan.FullId }),
            HttpStatusCode.Created);
        var viewer = await AddAsync(owner, PlatformLevels.Viewer);
        using var session = await SignInAsync(viewer.Email!);

        // It reads what an operator reads.
        Assert.Contains((await ReadAsync<List<CentreSummary>>(await session.GetAsync(Centres))), c => c.Id == centre.Id);
        Assert.Equal(slug, (await ReadAsync<CentreDetail>(await session.GetAsync($"{Centres}/{centre.Id}"))).Slug);
        using (var features = await session.GetAsync($"{Centres}/{centre.Id}/features"))
        {
            Assert.Equal(HttpStatusCode.OK, features.StatusCode);
        }

        using (var billing = await session.GetAsync("/api/platform/billing"))
        {
            Assert.Equal(HttpStatusCode.OK, billing.StatusCode);
        }

        // Every change answers read_only, before the endpoint's own checks run.
        (HttpMethod Method, string Path, object? Body)[] changes =
        [
            (HttpMethod.Post, Centres, new { slug = slug + "x", name = "Another", hostName = slug + "x.test", planId = Plan.BasicId }),
            (HttpMethod.Put, $"{Centres}/{centre.Id}", new { name = "Renamed", phone = (string?)null, address = (string?)null }),
            (HttpMethod.Put, $"{Centres}/{centre.Id}/status", new { status = 2 }),
            (HttpMethod.Put, $"{Centres}/{centre.Id}/features/{FeatureKeys.Exams}", new { enabled = true }),
            (HttpMethod.Post, $"{Centres}/{centre.Id}/managers", new { fullName = "M", email = $"m@{slug}.test", password = TestUsers.Password }),
            (HttpMethod.Delete, $"{Centres}/{centre.Id}/domains/{centre.Domains[0].Id}", null),
            (HttpMethod.Post, $"{Centres}/{centre.Id}/billing/payments", new { amountPiasters = 100, paidOn = "2026-12-01", method = "cash" }),
            (HttpMethod.Post, "/api/platform/backup", null),
            (HttpMethod.Put, "/api/platform/branding", new { }),
        ];
        foreach (var (method, path, body) in changes)
        {
            Assert.Equal(ErrorCodesReadOnly, await ProblemCodeAsync(await session.SendAsync(method, path, body), HttpStatusCode.Forbidden));
        }

        // Nothing changed.
        var after = await ReadAsync<CentreDetail>(await owner.GetAsync($"{Centres}/{centre.Id}"));
        Assert.Equal(("Centre " + slug, 1, centre.Managers.Count), (after.Name, (int)after.Status, after.Managers.Count));

        // Its own password and signing out still work.
        using (var password = await session.PostAsync("/api/auth/password", new { currentPassword = TestUsers.Password, newPassword = "New-pass-456" }))
        {
            Assert.Equal(HttpStatusCode.NoContent, password.StatusCode);
        }

        using (var logout = await session.PostAsync("/api/auth/logout"))
        {
            Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(viewer.Email!, "New-pass-456"));
    }

    private const string ErrorCodesReadOnly = "read_only";

    // ---- Who may change whom -------------------------------------------------------------------

    [Fact]
    public async Task A_full_account_runs_operators_and_viewers_but_only_the_owner_gives_full_access()
    {
        using var owner = await OwnerAsync();
        var ownerId = (await ReadAsync<Me>(await owner.GetAsync("/api/auth/me"))).Id;
        var full = await AddAsync(owner, PlatformLevels.Full);
        var otherFull = await AddAsync(owner, PlatformLevels.Full);
        using var session = await SignInAsync(full.Email!);

        // It adds and changes operators and viewers.
        var viewer = await AddAsync(session, PlatformLevels.Viewer);
        var promoted = await ReadAsync<PlatformAccountView>(await session.SendAsync(
            HttpMethod.Put, $"{Accounts}/{viewer.Id}", new { fullName = "Promoted", email = viewer.Email, level = PlatformLevels.Centres }));
        Assert.Equal(("Promoted", PlatformLevels.Centres), (promoted.FullName, promoted.Level));

        // Full access is the owner's to give.
        Assert.Contains("not_owner", await ErrorsAsync(
            await session.PostAsync(Accounts, new { fullName = "F", email = NewEmail("f"), password = TestUsers.Password, level = PlatformLevels.Full }),
            "level", HttpStatusCode.Conflict));
        Assert.Contains("not_owner", await ErrorsAsync(
            await session.SendAsync(HttpMethod.Put, $"{Accounts}/{viewer.Id}", new { fullName = "Promoted", email = viewer.Email, level = PlatformLevels.Full }),
            "level", HttpStatusCode.Conflict));

        // Other full accounts and the owner are out of its reach; so is its own account.
        Assert.Contains("not_owner", await ErrorsAsync(
            await session.SendAsync(HttpMethod.Put, $"{Accounts}/{otherFull.Id}/active", new { active = false }), "id", HttpStatusCode.Conflict));
        Assert.Contains("not_owner", await ErrorsAsync(
            await session.SendAsync(HttpMethod.Delete, $"{Accounts}/{otherFull.Id}", null), "id", HttpStatusCode.Conflict));
        Assert.Contains("is_owner", await ErrorsAsync(
            await session.SendAsync(HttpMethod.Put, $"{Accounts}/{ownerId}/active", new { active = false }), "id", HttpStatusCode.Conflict));
        Assert.Contains("is_owner", await ErrorsAsync(
            await session.SendAsync(HttpMethod.Put, $"{Accounts}/{ownerId}", new { fullName = "Taken", email = "admin@platform.test", level = PlatformLevels.Viewer }),
            "id", HttpStatusCode.Conflict));
        Assert.Contains("self", await ErrorsAsync(
            await session.SendAsync(HttpMethod.Put, $"{Accounts}/{full.Id}", new { fullName = "Me", email = full.Email, level = PlatformLevels.Centres }),
            "id", HttpStatusCode.Conflict));

        // The owner changes full accounts, but not itself.
        var demoted = await ReadAsync<PlatformAccountView>(await owner.SendAsync(
            HttpMethod.Put, $"{Accounts}/{otherFull.Id}", new { fullName = otherFull.FullName, email = otherFull.Email, level = PlatformLevels.Viewer }));
        Assert.Equal(PlatformLevels.Viewer, demoted.Level);
        Assert.Contains("self", await ErrorsAsync(
            await owner.SendAsync(HttpMethod.Put, $"{Accounts}/{ownerId}/active", new { active = false }), "id", HttpStatusCode.Conflict));

        var list = await ReadAsync<List<PlatformAccountView>>(await owner.GetAsync(Accounts));
        Assert.Equal(PlatformLevels.Owner, list.Single(a => a.Id == ownerId).Level);
        Assert.True(list.Single(a => a.Id == ownerId).IsActive);
    }

    [Fact]
    public async Task An_account_that_lost_full_access_cannot_slip_a_change_in_before_its_session_ends()
    {
        using var owner = await OwnerAsync();
        var full = await AddAsync(owner, PlatformLevels.Full);
        using var session = await SignInAsync(full.Email!);

        // The owner takes full access back; the open session still carries the old roles for a moment.
        await ReadAsync<PlatformAccountView>(await owner.SendAsync(
            HttpMethod.Put, $"{Accounts}/{full.Id}", new { fullName = full.FullName, email = full.Email, level = PlatformLevels.Centres }));

        Assert.Contains("not_full_admin", await ErrorsAsync(
            await session.PostAsync(Accounts, new { fullName = "Late", email = NewEmail("late"), password = TestUsers.Password, level = PlatformLevels.Viewer }),
            "id", HttpStatusCode.Conflict));
    }

    // ---- Details, deactivation and deletion ----------------------------------------------------

    [Fact]
    public async Task Bad_or_duplicate_details_are_refused()
    {
        using var owner = await OwnerAsync();

        Assert.Contains("duplicate", await ErrorsAsync(
            await owner.PostAsync(Accounts, new { fullName = "Twin", email = "OPERATOR@platform.test", password = TestUsers.Password, level = "viewer" }),
            "email", HttpStatusCode.BadRequest));
        Assert.Contains("required", await ErrorsAsync(
            await owner.PostAsync(Accounts, new { fullName = "No mail", email = "", password = TestUsers.Password, level = "viewer" }),
            "email", HttpStatusCode.BadRequest));
        Assert.Contains("invalid_email", await ErrorsAsync(
            await owner.PostAsync(Accounts, new { fullName = "Bad mail", email = "not-an-email", password = TestUsers.Password, level = "viewer" }),
            "email", HttpStatusCode.BadRequest));
        Assert.Contains("weak_password", await ErrorsAsync(
            await owner.PostAsync(Accounts, new { fullName = "Weak", email = NewEmail("weak"), password = "short", level = "viewer" }),
            "password", HttpStatusCode.BadRequest));

        foreach (var level in new[] { "owner", "admin", "" })
        {
            var codes = await ErrorsAsync(
                await owner.PostAsync(Accounts, new { fullName = "Level", email = NewEmail("lvl"), password = TestUsers.Password, level }),
                "level", HttpStatusCode.BadRequest);
            Assert.Contains(level.Length == 0 ? "required" : "out_of_range", codes);
        }

        var viewer = await AddAsync(owner, PlatformLevels.Viewer);
        Assert.Contains("duplicate", await ErrorsAsync(
            await owner.SendAsync(HttpMethod.Put, $"{Accounts}/{viewer.Id}", new { fullName = "V", email = "admin@platform.test" }),
            "email", HttpStatusCode.BadRequest));

        using var missing = await owner.SendAsync(HttpMethod.Put, $"{Accounts}/999999/active", new { active = false });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        // A centre's account is not a platform account, whatever its id.
        using var centreAccount = await owner.SendAsync(HttpMethod.Put, $"{Accounts}/{fixture.Users.AlnoorManager.Id}/active", new { active = false });
        Assert.Equal(HttpStatusCode.NotFound, centreAccount.StatusCode);
    }

    [Fact]
    public async Task A_new_password_and_a_new_level_are_set_from_the_edit()
    {
        using var owner = await OwnerAsync();
        var account = await AddAsync(owner, PlatformLevels.Centres);

        var edited = await ReadAsync<PlatformAccountView>(await owner.SendAsync(HttpMethod.Put, $"{Accounts}/{account.Id}", new
        {
            fullName = "Renamed",
            email = account.Email,
            level = PlatformLevels.Viewer,
            password = "Fresh-pass-789",
        }));
        Assert.Equal(("Renamed", PlatformLevels.Viewer), (edited.FullName, edited.Level));
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(account.Email!));

        using var session = await SignInAsync(account.Email!, "Fresh-pass-789");
        Assert.Equal(PlatformLevels.Viewer, (await ReadAsync<Me>(await session.GetAsync("/api/auth/me"))).PlatformLevel);

        // No level keeps the current one.
        var kept = await ReadAsync<PlatformAccountView>(await owner.SendAsync(
            HttpMethod.Put, $"{Accounts}/{account.Id}", new { fullName = "Renamed again", email = account.Email }));
        Assert.Equal(PlatformLevels.Viewer, kept.Level);
    }

    [Fact]
    public async Task A_deactivated_account_cannot_sign_in_until_it_is_reactivated()
    {
        using var owner = await OwnerAsync();
        var account = await AddAsync(owner, PlatformLevels.Centres);
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(account.Email!));

        var stopped = await ReadAsync<PlatformAccountView>(await owner.SendAsync(HttpMethod.Put, $"{Accounts}/{account.Id}/active", new { active = false }));
        Assert.False(stopped.IsActive);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(account.Email!));

        Assert.Contains("required", await ErrorsAsync(
            await owner.SendAsync(HttpMethod.Put, $"{Accounts}/{account.Id}/active", new { }), "active", HttpStatusCode.BadRequest));

        var back = await ReadAsync<PlatformAccountView>(await owner.SendAsync(HttpMethod.Put, $"{Accounts}/{account.Id}/active", new { active = true }));
        Assert.True(back.IsActive);
        Assert.Equal(HttpStatusCode.OK, await SignInStatusAsync(account.Email!));
    }

    [Fact]
    public async Task An_account_that_recorded_nothing_is_deleted_and_one_that_did_is_kept()
    {
        using var owner = await OwnerAsync();
        var fresh = await AddAsync(owner, PlatformLevels.Viewer);
        var removed = await ReadAsync<PlatformAccountView>(await owner.SendAsync(HttpMethod.Delete, $"{Accounts}/{fresh.Id}", null));
        Assert.Equal(fresh.Id, removed.Id);
        Assert.DoesNotContain(await ReadAsync<List<PlatformAccountView>>(await owner.GetAsync(Accounts)), a => a.Id == fresh.Id);
        Assert.Equal(HttpStatusCode.Unauthorized, await SignInStatusAsync(fresh.Email!));

        // An operator switches a centre's feature: the centre's row names the account, so it stays.
        var worker = await AddAsync(owner, PlatformLevels.Centres);
        var slug = "d" + Guid.NewGuid().ToString("N")[..12];
        var centre = await ReadAsync<CentreDetail>(
            await owner.PostAsync(Centres, new { slug, name = "Centre " + slug, hostName = slug + ".test", planId = Plan.FullId }),
            HttpStatusCode.Created);
        using (var session = await SignInAsync(worker.Email!))
        {
            await ReadAsync<FeatureState>(await session.SendAsync(
                HttpMethod.Put, $"{Centres}/{centre.Id}/features/{FeatureKeys.Exams}", new { enabled = true }));
        }

        Assert.Contains("has_records", await ErrorsAsync(
            await owner.SendAsync(HttpMethod.Delete, $"{Accounts}/{worker.Id}", null), "id", HttpStatusCode.Conflict));
        Assert.Contains(await ReadAsync<List<PlatformAccountView>>(await owner.GetAsync(Accounts)), a => a.Id == worker.Id);
    }
}
