using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Auth;

/// <summary>
/// Per-employee permissions on top of the manager and employee roles: what each one opens on the
/// server, the front-desk defaults, changes that count from the next request, the audit entry and
/// the centre's own accounts only. Each test makes its own centre on the full plan.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PermissionTests(ApiFixture fixture)
{
    private const string EmployeePhone = "01000000007";
    private const int Missing = 999999;

    private static readonly string[] FrontDeskKeys = ["payments", "attendance", "exams", "students"];

    private sealed record Centre(int Id, string Host, BrowserSession Manager, BrowserSession Employee, int ManagerId, int EmployeeId, CentreData Data);

    private sealed record Call(HttpMethod Method, string Path, object? Body = null)
    {
        public override string ToString() => $"{Method} {Path}";
    }

    /// <summary>The endpoints each permission opens. Ids that do not exist keep allowed calls from changing anything.</summary>
    private static Dictionary<string, Call[]> Endpoints(CentreData data) => new()
    {
        ["payments"] = [new(HttpMethod.Post, "/api/payments", new { studentId = Missing, amountPiasters = 100 })],
        ["void_receipts"] = [new(HttpMethod.Post, $"/api/payments/{Missing}/void", new { reason = "Wrong student" })],
        ["discounts"] = [new(HttpMethod.Put, $"/api/charges/{Missing}/discount", new { discountPiasters = 0 })],
        ["attendance"] =
        [
            new(HttpMethod.Put, $"/api/groups/{Missing}/sessions/2026-09-05", new { records = Array.Empty<object>() }),
            new(HttpMethod.Post, $"/api/groups/{Missing}/scan", new { code = "nothing" }),
        ],
        ["exams"] =
        [
            new(HttpMethod.Post, "/api/exams", new { }),
            new(HttpMethod.Put, $"/api/exams/{Missing}", new { }),
            new(HttpMethod.Put, $"/api/exams/{Missing}/results", new { }),
        ],
        ["students"] =
        [
            new(HttpMethod.Post, "/api/students", new { }),
            new(HttpMethod.Put, $"/api/students/{Missing}", new { }),
            new(HttpMethod.Post, $"/api/groups/{data.GroupId}/enrollments", new { studentId = Missing }),
            new(HttpMethod.Post, $"/api/groups/{data.GroupId}/enrollments/{Missing}/end"),
            new(HttpMethod.Post, $"/api/groups/{Missing}/waiting", new { studentId = Missing }),
            new(HttpMethod.Delete, $"/api/groups/{Missing}/waiting/{Missing}"),
        ],
        ["groups"] =
        [
            new(HttpMethod.Post, "/api/groups", new { }),
            new(HttpMethod.Put, $"/api/groups/{Missing}", new { }),
            new(HttpMethod.Post, $"/api/groups/{Missing}/archive"),
            new(HttpMethod.Post, $"/api/groups/{Missing}/restore"),
            new(HttpMethod.Post, $"/api/groups/{Missing}/session-changes/cancel", new { }),
            new(HttpMethod.Post, $"/api/groups/{Missing}/session-changes/make-up", new { }),
            new(HttpMethod.Delete, $"/api/groups/{Missing}/session-changes/{Missing}"),
            new(HttpMethod.Get, $"/api/groups/{Missing}/session-changes/{Missing}/messages"),
        ],
        ["expenses"] =
        [
            new(HttpMethod.Get, "/api/expenses"),
            new(HttpMethod.Get, $"/api/expenses/{Missing}"),
            new(HttpMethod.Post, "/api/expenses", new { }),
            new(HttpMethod.Post, $"/api/expenses/{Missing}/void", new { reason = "Typo" }),
            new(HttpMethod.Post, "/api/expenses/export"),
        ],
        ["finance_reports"] =
        [
            new(HttpMethod.Get, "/api/reports/monthly?month=2026-09"),
            new(HttpMethod.Get, "/api/reports/profit?month=2026-09"),
            new(HttpMethod.Post, "/api/charges/export"),
            new(HttpMethod.Post, "/api/payments/export"),
            new(HttpMethod.Post, "/api/reports/overdue/export"),
        ],
        ["audit_log"] = [new(HttpMethod.Get, "/api/audit"), new(HttpMethod.Post, "/api/audit/export")],
    };

    private async Task<Centre> CentreAsync()
    {
        var slug = "p" + Guid.NewGuid().ToString("N")[..12];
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
            centreId, new NewUser("Permit Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));

        EduCore.Domain.Centres.Centre entity;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centreId);
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Permit", manager);
        var managerSession = await SignInAsync(host, $"manager@{host}");
        foreach (var feature in new[] { "exams", "expenses", "teacher_payroll" })
        {
            using var on = await managerSession.SendAsync(HttpMethod.Put, $"/api/features/{feature}", new { enabled = true });
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }

        var employee = await ReadAsync<StaffView>(
            await managerSession.PostAsync("/api/users", new { fullName = "Desk Employee", phone = EmployeePhone, role = Roles.Employee, password = TestUsers.Password }),
            HttpStatusCode.Created);
        return new Centre(centreId, host, managerSession, await SignInAsync(host, EmployeePhone), manager.Id, employee.Id, data);
    }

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

    private static Task<HttpResponseMessage> SetAsync(BrowserSession manager, int userId, params string[] permissions) =>
        manager.SendAsync(HttpMethod.Put, $"/api/users/{userId}/permissions", new { permissions });

    private static async Task<StaffView> GrantAsync(Centre centre, params string[] permissions) =>
        await ReadAsync<StaffView>(await SetAsync(centre.Manager, centre.EmployeeId, permissions));

    /// <summary>The permission key of a refusal, or null when the call was not refused for a permission.</summary>
    private static async Task<string?> RefusedForAsync(BrowserSession browser, Call call)
    {
        using var response = await browser.SendAsync(call.Method, call.Path, call.Body);
        var body = await response.Content.ReadAsStringAsync();
        Assert.NotEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        if (response.StatusCode != HttpStatusCode.Forbidden)
        {
            return null;
        }

        using var json = JsonDocument.Parse(body);
        Assert.True(json.RootElement.TryGetProperty("code", out var code), $"{call}: 403 without a code: {body}");
        Assert.Equal(ErrorCodes.PermissionDenied, code.GetString());
        return json.RootElement.GetProperty("permission").GetString();
    }

    [Fact]
    public void The_front_desk_set_is_what_the_migration_gives_existing_accounts()
    {
        // The migration writes this number into every existing account (and keeps it as the column's default).
        Assert.Equal(57, (int)StaffPermissions.FrontDesk);
        Assert.Equal(FrontDeskKeys, StaffPermissions.Keys(StaffPermissions.FrontDesk));
        Assert.Equal(10, StaffPermissions.All.Count);
        Assert.Equal(StaffPermissions.All.Count, StaffPermissions.All.Select(p => p.Key).Distinct().Count());
    }

    [Fact]
    public async Task An_account_stored_before_permissions_keeps_what_employees_could_do()
    {
        // A row written without the column, as the rows that existed when the migration ran.
        var phone = "0155" + Random.Shared.Next(1000000, 9999999).ToString(CultureInfo.InvariantCulture);
        await using var connection = new SqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        await using var insert = connection.CreateCommand();
        insert.CommandText = """
            INSERT INTO Users (CentreId, FullName, IsActive, CreatedAtUtc, UserName, NormalizedUserName, PhoneNumber,
                EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
            OUTPUT INSERTED.Permissions
            VALUES (@centre, N'Old Employee', 1, SYSUTCDATETIME(), @name, UPPER(@name), @phone, 0, 0, 0, 1, 0)
            """;
        insert.Parameters.AddWithValue("@centre", fixture.Centres.Mostakbal.Id);
        insert.Parameters.AddWithValue("@name", "old-" + phone);
        insert.Parameters.AddWithValue("@phone", phone);
        var stored = (int)(await insert.ExecuteScalarAsync())!;
        await using (var delete = connection.CreateCommand())
        {
            delete.CommandText = "DELETE FROM Users WHERE PhoneNumber = @phone AND CentreId = @centre";
            delete.Parameters.AddWithValue("@centre", fixture.Centres.Mostakbal.Id);
            delete.Parameters.AddWithValue("@phone", phone);
            await delete.ExecuteNonQueryAsync();
        }

        Assert.Equal(StaffPermissions.FrontDesk, (StaffRights)stored);
    }

    [Fact]
    public async Task A_new_employee_gets_the_front_desk_set_and_managers_have_everything()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;

        var list = await ReadAsync<List<StaffView>>(await manager.GetAsync("/api/users"));
        Assert.Equal(FrontDeskKeys, list.Single(u => u.Id == centre.EmployeeId).Permissions);
        Assert.Equal(StaffPermissions.All.Select(p => p.Key), list.Single(u => u.Id == centre.ManagerId).Permissions);

        using (var me = JsonDocument.Parse(await (await employee.GetAsync("/api/auth/me")).Content.ReadAsStringAsync()))
        {
            Assert.Equal(FrontDeskKeys, me.RootElement.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        }

        using (var me = JsonDocument.Parse(await (await manager.GetAsync("/api/auth/me")).Content.ReadAsStringAsync()))
        {
            Assert.Equal(10, me.RootElement.GetProperty("permissions").GetArrayLength());
        }

        // The front desk: payments, attendance, exams and students open; nothing else does.
        var endpoints = Endpoints(centre.Data);
        foreach (var (key, calls) in endpoints)
        {
            foreach (var call in calls)
            {
                var refused = await RefusedForAsync(employee, call);
                Assert.True(FrontDeskKeys.Contains(key) ? refused is null : refused == key, $"{call}: refused for {refused ?? "nothing"}");
            }
        }
    }

    [Fact]
    public async Task Each_permission_opens_its_own_endpoints_and_no_others()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        var endpoints = Endpoints(centre.Data);

        await GrantAsync(centre);
        foreach (var (key, calls) in endpoints)
        {
            foreach (var call in calls)
            {
                Assert.Equal(key, await RefusedForAsync(employee, call));
            }
        }

        foreach (var granted in StaffPermissions.All.Select(p => p.Key))
        {
            Assert.Equal([granted], (await GrantAsync(centre, granted)).Permissions);
            foreach (var (key, calls) in endpoints)
            {
                foreach (var call in calls)
                {
                    var refused = await RefusedForAsync(employee, call);
                    Assert.True(key == granted ? refused is null : refused == key, $"With {granted}, {call}: refused for {refused ?? "nothing"}");
                }
            }
        }

        // Managers are never refused, whatever their own column holds.
        await using (var db = fixture.CreateDbContext())
        {
            var row = await db.Users.SingleAsync(u => u.Id == centre.ManagerId);
            row.Permissions = StaffRights.None;
            await db.SaveChangesAsync();
        }

        foreach (var call in endpoints.Values.SelectMany(c => c))
        {
            Assert.Null(await RefusedForAsync(manager, call));
        }
    }

    [Fact]
    public async Task A_refusal_says_in_arabic_what_is_missing()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;

        using var response = await employee.GetAsync("/api/expenses");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("permission_denied", json.RootElement.GetProperty("code").GetString());
        Assert.Equal("expenses", json.RootElement.GetProperty("permission").GetString());
        Assert.Equal(
            "حسابك ليس له صلاحية «المصروفات». يستطيع مدير السنتر إضافتها لك من صفحة الحسابات.",
            json.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_change_counts_from_the_next_request_without_signing_out_and_is_audited()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        var voidCall = new Call(HttpMethod.Post, $"/api/payments/{centre.Data.PaymentId}/void", new { reason = "Wrong student" });

        Assert.Equal("void_receipts", await RefusedForAsync(employee, voidCall));

        var view = await GrantAsync(centre, "payments", "void_receipts", "attendance", "students");
        Assert.Equal(["payments", "void_receipts", "attendance", "students"], view.Permissions);

        // The same session, no new sign-in: voiding now works, and exams (taken away) do not.
        var voided = await ReadAsync<PaymentView>(await employee.PostAsync($"/api/payments/{centre.Data.PaymentId}/void", new { reason = "Wrong student" }));
        Assert.True(voided.IsVoided);
        Assert.Equal("exams", await RefusedForAsync(employee, new Call(HttpMethod.Post, "/api/exams", new { })));
        using (var me = JsonDocument.Parse(await (await employee.GetAsync("/api/auth/me")).Content.ReadAsStringAsync()))
        {
            Assert.Equal(view.Permissions, me.RootElement.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()));
        }

        // One entry naming what was added and what was taken away; setting the same set again records nothing.
        await GrantAsync(centre, "payments", "void_receipts", "attendance", "students");
        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=settings"));
        var entry = Assert.Single(trail.Items, i => i.Action == AuditActions.StaffPermissionsSet);
        Assert.Equal((centre.EmployeeId.ToString(CultureInfo.InvariantCulture), "Permit Manager"), (entry.EntityRef, entry.ActorName));
        using var details = JsonDocument.Parse(entry.Details!);
        Assert.Equal("Desk Employee", details.RootElement.GetProperty("fullName").GetString());
        Assert.Equal(["void_receipts"], details.RootElement.GetProperty("added").EnumerateArray().Select(p => p.GetString()));
        Assert.Equal(["exams"], details.RootElement.GetProperty("removed").EnumerateArray().Select(p => p.GetString()));

        // A deactivated account has nothing, even before its session ends.
        await using (var db = fixture.CreateDbContext())
        {
            var row = await db.Users.SingleAsync(u => u.Id == centre.EmployeeId);
            row.IsActive = false;
            await db.SaveChangesAsync();
        }

        Assert.Equal("payments", await RefusedForAsync(employee, new Call(HttpMethod.Post, "/api/payments", new { studentId = Missing, amountPiasters = 100 })));
    }

    [Fact]
    public async Task Only_a_manager_sets_permissions_and_only_for_employees_of_their_centre()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;

        async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field, HttpStatusCode expected)
        {
            using (response)
            {
                var body = await response.Content.ReadAsStringAsync();
                Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {body}");
                using var json = JsonDocument.Parse(body);
                return [.. json.RootElement.GetProperty("errors").GetProperty(field).EnumerateArray().Select(c => c.GetString()!)];
            }
        }

        Assert.Equal([ErrorCodes.OutOfRange], await ErrorsAsync(await SetAsync(manager, centre.EmployeeId, "payments", "everything"), "permissions", HttpStatusCode.BadRequest));
        Assert.Equal([ErrorCodes.Required], await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/users/{centre.EmployeeId}/permissions", new { }), "permissions", HttpStatusCode.BadRequest));
        Assert.Equal([ErrorCodes.Self], await ErrorsAsync(await SetAsync(manager, centre.ManagerId), "id", HttpStatusCode.Conflict));

        var other = await ReadAsync<StaffView>(
            await manager.PostAsync("/api/users", new { fullName = "Second Manager", phone = "01000000008", role = Roles.Manager, password = TestUsers.Password }),
            HttpStatusCode.Created);
        Assert.Equal([ErrorCodes.IsManager], await ErrorsAsync(await SetAsync(manager, other.Id, "payments"), "id", HttpStatusCode.Conflict));

        // Another centre's employee is not found, and stays as it was.
        using (var response = await SetAsync(manager, fixture.Users.AlnoorEmployee.Id))
        {
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(StaffPermissions.FrontDesk, (await db.Users.SingleAsync(u => u.Id == fixture.Users.AlnoorEmployee.Id)).Permissions);
        }

        // An employee cannot give themself anything, even with every permission.
        await GrantAsync(centre, [.. StaffPermissions.All.Select(p => p.Key)]);
        using (var response = await SetAsync(employee, centre.EmployeeId, "audit_log"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Fact]
    public async Task The_day_shows_expenses_and_payouts_only_with_the_finance_reports()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;

        var plain = await ReadAsync<DailyCashReport>(await employee.GetAsync("/api/reports/daily?date=2026-09-03"));
        Assert.Equal((null, null), (plain.ExpensesPiasters, plain.PayoutsPiasters));

        await GrantAsync(centre, "finance_reports");
        var full = await ReadAsync<DailyCashReport>(await employee.GetAsync("/api/reports/daily?date=2026-09-03"));
        Assert.Equal((0, 0), (full.ExpensesPiasters, full.PayoutsPiasters));
        Assert.Equal(CentreData.PaidPiasters, full.ReceivedPiasters);
    }
}
