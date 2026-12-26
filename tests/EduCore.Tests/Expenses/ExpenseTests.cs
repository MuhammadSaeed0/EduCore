using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Expenses;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Expenses;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Expenses;

/// <summary>
/// Expenses (full plan, managers only): recorded with the signed-in manager as recorder, never
/// deleted but voided with a reason, audited, and taken off the month's cash in the profit report.
/// Each test creates its own centre, so the shared centres keep the feature off.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ExpenseTests(ApiFixture fixture)
{
    private sealed record Centre(int Id, string Host, BrowserSession Manager);

    private async Task<BrowserSession> AdminAsync()
    {
        var browser = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync("admin@platform.test", TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    /// <summary>A new centre with a signed-in manager; on the full plan with expenses on unless told otherwise.</summary>
    private async Task<Centre> CentreAsync(int planId = Plan.FullId, bool expenses = true)
    {
        using var admin = await AdminAsync();
        var slug = "e" + Guid.NewGuid().ToString("N")[..12];
        var detail = await ReadAsync<CentreDetail>(
            await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = slug + ".test", planId }),
            HttpStatusCode.Created);
        var email = $"manager@{slug}.test";
        await ReadAsync<ManagerView>(
            await admin.PostAsync($"/api/platform/centres/{detail.Id}/managers", new { fullName = "Money Manager", email, password = TestUsers.Password }),
            HttpStatusCode.Created);

        await fixture.KeepPasswordsAsync(slug + ".test");
        var manager = new BrowserSession(fixture.Factory, slug + ".test");
        using (var login = await manager.LoginAsync(email, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        if (expenses)
        {
            await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/expenses", new { enabled = true }));
        }

        return new Centre(detail.Id, slug + ".test", manager);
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
            Assert.True(response.StatusCode == expected, $"Expected {expected}, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static async Task<string?> ProblemCodeAsync(HttpResponseMessage response)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            if (body.Length == 0)
            {
                return null;
            }

            using var json = JsonDocument.Parse(body);
            return json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
        }
    }

    private static object Expense(int category = 1, int amountPiasters = 50000, string? spentOn = "2026-09-10", string? description = "إيجار سبتمبر") =>
        new { category, amountPiasters, spentOn, description };

    private static async Task<ExpenseView> AddAsync(BrowserSession manager, object body) =>
        await ReadAsync<ExpenseView>(await manager.PostAsync("/api/expenses", body), HttpStatusCode.Created);

    [Fact]
    public async Task A_manager_records_expenses_numbered_in_order_with_the_signed_in_recorder()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        var rent = await AddAsync(manager, new { category = 1, amountPiasters = 500000, spentOn = "2026-09-01", description = "  إيجار   سبتمبر ", recordedByName = "someone else" });
        Assert.Equal(1, rent.Number);
        Assert.Equal(ExpenseCategory.Rent, rent.Category);
        Assert.Equal("إيجار سبتمبر", rent.Description);
        Assert.Equal("Money Manager", rent.RecordedByName);
        Assert.False(rent.IsVoided);

        var paper = await AddAsync(manager, Expense(category: 4, amountPiasters: 12050, spentOn: "2026-09-15", description: "ورق تصوير"));
        var october = await AddAsync(manager, Expense(category: 3, amountPiasters: 30000, spentOn: "2026-10-02", description: "كهرباء"));
        Assert.Equal([2, 3], new[] { paper.Number, october.Number });

        var all = await ReadAsync<ExpensePage>(await manager.GetAsync("/api/expenses"));
        Assert.Equal([october.Id, paper.Id, rent.Id], all.Items.Select(e => e.Id));
        Assert.Equal(542050, all.AmountPiasters);

        var september = await ReadAsync<ExpensePage>(await manager.GetAsync("/api/expenses?from=2026-09-01&to=2026-09-30"));
        Assert.Equal([paper.Id, rent.Id], september.Items.Select(e => e.Id));
        Assert.Equal(512050, september.AmountPiasters);

        var supplies = await ReadAsync<ExpensePage>(await manager.GetAsync("/api/expenses?category=4"));
        Assert.Equal([paper.Id], supplies.Items.Select(e => e.Id));

        var one = await ReadAsync<ExpenseView>(await manager.GetAsync($"/api/expenses/{rent.Id}"));
        Assert.Equal(rent, one);

        Assert.Equal(["out_of_range"], await ErrorsAsync(await manager.GetAsync("/api/expenses?from=yesterday"), "from"));
    }

    [Theory]
    [InlineData("amountPiasters", 1, 0, "2026-09-10", "x", "out_of_range")]
    [InlineData("amountPiasters", 1, 100_000_001, "2026-09-10", "x", "out_of_range")]
    [InlineData("category", 7, 100, "2026-09-10", "x", "out_of_range")]
    [InlineData("category", 0, 100, "2026-09-10", "x", "out_of_range")]
    [InlineData("spentOn", 1, 100, "2099-01-01", "x", "in_future")]
    [InlineData("spentOn", 1, 100, "2019-12-31", "x", "out_of_range")]
    [InlineData("description", 1, 100, "2026-09-10", "   ", "required")]
    public async Task Invalid_expenses_are_refused(string field, int category, int amount, string spentOn, string description, string code)
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        Assert.Equal([code], await ErrorsAsync(await manager.PostAsync("/api/expenses", Expense(category, amount, spentOn, description)), field));
        Assert.Equal(["too_long"], await ErrorsAsync(
            await manager.PostAsync("/api/expenses", Expense(description: new string('x', 201))), "description"));
        Assert.Empty((await ReadAsync<ExpensePage>(await manager.GetAsync("/api/expenses"))).Items);
    }

    [Fact]
    public async Task Without_a_date_the_expense_is_dated_today_in_Egypt()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;

        var expense = await AddAsync(manager, Expense(spentOn: null));
        var today = fixture.Factory.Services.GetRequiredService<EduCore.Infrastructure.Common.CentreClock>().Today;
        Assert.Equal(today, expense.SpentOn);
    }

    [Fact]
    public async Task Expenses_are_voided_with_a_reason_kept_in_the_history_and_audited()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var kept = await AddAsync(manager, Expense(amountPiasters: 1000, description: "صيانة"));
        var wrong = await AddAsync(manager, Expense(amountPiasters: 9000, description: "مكرر"));

        Assert.Equal(["required"], await ErrorsAsync(await manager.PostAsync($"/api/expenses/{wrong.Id}/void", new { reason = " " }), "reason"));
        var voided = await ReadAsync<ExpenseView>(await manager.PostAsync($"/api/expenses/{wrong.Id}/void", new { reason = "سُجل مرتين" }));
        Assert.True(voided.IsVoided);
        Assert.Equal("Money Manager", voided.VoidedByName);
        Assert.Equal("سُجل مرتين", voided.VoidReason);
        Assert.Equal(["already_voided"], await ErrorsAsync(
            await manager.PostAsync($"/api/expenses/{wrong.Id}/void", new { reason = "again" }), "id", HttpStatusCode.Conflict));

        var all = await ReadAsync<ExpensePage>(await manager.GetAsync("/api/expenses"));
        Assert.Equal(2, all.Total);
        Assert.Equal(1000, all.AmountPiasters);
        var counting = await ReadAsync<ExpensePage>(await manager.GetAsync("/api/expenses?includeVoided=false"));
        Assert.Equal([kept.Id], counting.Items.Select(e => e.Id));

        using var missing = await manager.PostAsync("/api/expenses/999999/void", new { reason = "x" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=expenses"));
        Assert.Equal(
            [(AuditActions.ExpenseVoided, "2"), (AuditActions.ExpenseCreated, "2"), (AuditActions.ExpenseCreated, "1")],
            trail.Items.Select(i => (i.Action, i.EntityRef)));
        Assert.All(trail.Items, i => Assert.Equal("Money Manager", i.ActorName));
        using var details = JsonDocument.Parse(trail.Items[0].Details!);
        Assert.Equal("سُجل مرتين", details.RootElement.GetProperty("reason").GetString());
        Assert.Equal(9000, details.RootElement.GetProperty("amountPiasters").GetInt32());
    }

    [Fact]
    public async Task The_profit_report_takes_the_months_expenses_off_the_cash_received()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var seeded = await SeedPaymentAsync(centre);

        // A voided payment in the month is not cash received.
        var refunded = await ReadAsync<EduCore.Infrastructure.Billing.PaymentView>(await manager.PostAsync("/api/payments", new
        {
            studentId = seeded.StudentId,
            paidOn = "2026-09-20",
            allocations = new[] { new { chargeId = seeded.ChargeId, amountPiasters = 5000 } },
        }), HttpStatusCode.Created);
        await ReadAsync<EduCore.Infrastructure.Billing.PaymentView>(await manager.PostAsync($"/api/payments/{refunded.Id}/void", new { reason = "خطأ" }));

        await AddAsync(manager, Expense(category: 1, amountPiasters: 3000, spentOn: "2026-09-01"));
        await AddAsync(manager, Expense(category: 4, amountPiasters: 500, spentOn: "2026-09-20"));
        await AddAsync(manager, Expense(category: 4, amountPiasters: 700, spentOn: "2026-09-30"));
        await AddAsync(manager, Expense(category: 6, amountPiasters: 99999, spentOn: "2026-10-01"));
        var voided = await AddAsync(manager, Expense(category: 2, amountPiasters: 88888, spentOn: "2026-09-05"));
        await ReadAsync<ExpenseView>(await manager.PostAsync($"/api/expenses/{voided.Id}/void", new { reason = "خطأ" }));

        var report = await ReadAsync<ProfitReport>(await manager.GetAsync("/api/reports/profit?month=2026-09"));
        Assert.Equal(CentreData.PaidPiasters, report.CashReceivedPiasters);
        Assert.Equal(4200, report.ExpensesPiasters);
        Assert.Equal(CentreData.PaidPiasters - 4200, report.NetPiasters);
        Assert.Equal(
            [new ExpenseCategoryLine(ExpenseCategory.Rent, 1, 3000), new ExpenseCategoryLine(ExpenseCategory.Supplies, 2, 1200)],
            report.Categories);

        var quiet = await ReadAsync<ProfitReport>(await manager.GetAsync("/api/reports/profit?month=2026-08"));
        Assert.Equal(new ProfitReport(new DateOnly(2026, 8, 1), 0, 0, 0, 0, 0, []), quiet with { Categories = [] });
        Assert.Empty(quiet.Categories);

        Assert.Equal(["out_of_range"], await ErrorsAsync(await manager.GetAsync("/api/reports/profit?month=2026-13"), "month"));
        Assert.Equal(["out_of_range"], await ErrorsAsync(await manager.GetAsync("/api/reports/profit?month=2019-12"), "month"));
    }

    /// <summary>The fixture's usual data (a September payment of <see cref="CentreData.PaidPiasters"/>) in this centre.</summary>
    private async Task<CentreData> SeedPaymentAsync(Centre centre)
    {
        EduCore.Domain.Centres.Centre entity;
        EduCore.Infrastructure.Identity.ApplicationUser recorder;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centre.Id);
            recorder = await db.Users.SingleAsync(u => u.CentreId == centre.Id);
        }

        return await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Profit", recorder);
    }

    [Fact]
    public async Task Expenses_need_the_feature_and_the_full_plan()
    {
        var off = await CentreAsync(expenses: false);
        using (var manager = off.Manager)
        {
            Assert.Equal("feature_disabled", await ProblemCodeAsync(await manager.GetAsync("/api/expenses")));
            Assert.Equal("feature_disabled", await ProblemCodeAsync(await manager.PostAsync("/api/expenses", Expense())));
            Assert.Equal("feature_disabled", await ProblemCodeAsync(await manager.GetAsync("/api/reports/profit?month=2026-09")));
        }

        var basic = await CentreAsync(Plan.BasicId, expenses: false);
        using (var manager = basic.Manager)
        {
            Assert.Equal(["not_in_plan"], await ErrorsAsync(
                await manager.SendAsync(HttpMethod.Put, "/api/features/expenses", new { enabled = true }), "key", HttpStatusCode.Conflict));
            Assert.Equal("feature_disabled", await ProblemCodeAsync(await manager.GetAsync("/api/expenses")));
        }
    }

    [Fact]
    public async Task Employees_cannot_see_or_record_expenses_even_with_the_feature_on()
    {
        using var manager = new BrowserSession(fixture.Factory, "alnoor.test");
        using (var login = await manager.LoginAsync("manager@alnoor.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/expenses", new { enabled = true }));
        try
        {
            using var employee = new BrowserSession(fixture.Factory, "alnoor.test");
            using (var login = await employee.LoginAsync("01000000002", TestUsers.Password))
            {
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            }

            foreach (var response in new[]
            {
                await employee.GetAsync("/api/expenses"),
                await employee.PostAsync("/api/expenses", Expense()),
                await employee.GetAsync("/api/reports/profit?month=2026-09"),
            })
            {
                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
                Assert.NotEqual("feature_disabled", await ProblemCodeAsync(response));
            }

            Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/api/expenses")).StatusCode);
        }
        finally
        {
            await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/expenses", new { enabled = false }));
        }
    }

    [Fact]
    public async Task A_centre_never_sees_or_voids_another_centres_expenses()
    {
        var first = await CentreAsync();
        var second = await CentreAsync();
        using var a = first.Manager;
        using var b = second.Manager;

        var secret = await AddAsync(a, Expense(amountPiasters: 77700, description: "سري"));
        await AddAsync(b, Expense(amountPiasters: 100));

        var theirs = await ReadAsync<ExpensePage>(await b.GetAsync("/api/expenses"));
        Assert.DoesNotContain(theirs.Items, e => e.Id == secret.Id);
        Assert.Equal(100, theirs.AmountPiasters);
        Assert.Equal(1, theirs.Items.Single().Number);

        using (var read = await b.GetAsync($"/api/expenses/{secret.Id}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        }

        using (var voiding = await b.PostAsync($"/api/expenses/{secret.Id}/void", new { reason = "x" }))
        {
            Assert.Equal(HttpStatusCode.NotFound, voiding.StatusCode);
        }

        Assert.False((await ReadAsync<ExpenseView>(await a.GetAsync($"/api/expenses/{secret.Id}"))).IsVoided);
        Assert.Equal(100, (await ReadAsync<ProfitReport>(await b.GetAsync("/api/reports/profit?month=2026-09"))).ExpensesPiasters);
    }
}
