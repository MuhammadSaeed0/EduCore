using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Billing;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Expenses;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Billing;

/// <summary>
/// Giving money back out of a payment. Each test creates its own centre with the usual sample rows:
/// a September charge of 250 with 100 paid by receipt 1 on 3 September.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class RefundTests(ApiFixture fixture)
{
    private sealed record Centre(
        int Id, BrowserSession Manager, BrowserSession Employee, int ManagerId, int EmployeeId, CentreData Data, EduCore.Domain.Centres.Centre Entity);

    private async Task<Centre> CentreAsync()
    {
        var slug = "r" + Guid.NewGuid().ToString("N")[..12];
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

        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
            TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Refund Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));
            TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Refund Employee", null, "01000000009", TestUsers.Password, Roles.Employee)));
        }

        EduCore.Domain.Centres.Centre entity;
        ApplicationUser manager;
        ApplicationUser employee;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centreId);
            manager = await db.Users.SingleAsync(u => u.Email == $"manager@{host}");
            employee = await db.Users.SingleAsync(u => u.CentreId == centreId && u.Id != manager.Id);
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Refund", manager);
        return new Centre(
            centreId, await SignInAsync(host, $"manager@{host}"), await SignInAsync(host, "01000000009"), manager.Id, employee.Id, data, entity);
    }

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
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

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field, HttpStatusCode expected = HttpStatusCode.BadRequest)
    {
        using (response)
        {
            Assert.Equal(expected, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static Task<HttpResponseMessage> RefundAsync(
        BrowserSession session, int paymentId, int chargeId, int amount, string? on = "2026-09-20",
        string? reason = "Left the group", int? method = null, bool discount = false) =>
        session.PostAsync($"/api/payments/{paymentId}/refunds", new
        {
            chargeId,
            amountPiasters = amount,
            refundedOn = on,
            reason,
            method,
            discountRemainder = discount,
        });

    private static async Task<PaymentView> PayAsync(BrowserSession session, int studentId, string paidOn, params (int ChargeId, int Amount)[] parts) =>
        await ReadAsync<PaymentView>(
            await session.PostAsync("/api/payments", new
            {
                studentId,
                paidOn,
                allocations = parts.Select(p => new { chargeId = p.ChargeId, amountPiasters = p.Amount }).ToArray(),
            }),
            HttpStatusCode.Created);

    private async Task<MonthlyCharge> ChargeAsync(Centre centre, int id)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        return await db.MonthlyCharges.SingleAsync(c => c.Id == id);
    }

    /// <summary>An October charge of 300 in the same group.</summary>
    private async Task<int> OctoberChargeAsync(Centre centre)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        var charge = new MonthlyCharge
        {
            StudentId = centre.Data.StudentId, GroupId = centre.Data.GroupId, Month = new DateOnly(2026, 10, 1), AmountPiasters = 30000,
        };
        db.Add(charge);
        await db.SaveChangesAsync();
        return charge.Id;
    }

    [Fact]
    public async Task A_refund_makes_the_charge_unpaid_by_that_much_and_stays_on_the_payment()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;

        var view = await ReadAsync<PaymentView>(await RefundAsync(manager, centre.Data.PaymentId, centre.Data.ChargeId, 4000, reason: "  Missed two weeks  "));

        // The payment keeps its amount; the refund is under it, recorded by whoever is signed in.
        Assert.Equal((10000, 4000, false), (view.AmountPiasters, view.RefundedPiasters, view.IsVoided));
        var line = Assert.Single(view.Allocations);
        Assert.Equal((10000, 4000, 19000), (line.AmountPiasters, line.RefundedPiasters, line.ChargeRemainingPiasters));
        var refund = Assert.Single(view.Refunds);
        Assert.Equal(
            (centre.Data.ChargeId, 4000, new DateOnly(2026, 9, 20), PaymentMethod.Cash, "Missed two weeks", "Refund Manager"),
            (refund.ChargeId, refund.AmountPiasters, refund.RefundedOn, refund.Method, refund.Reason, refund.RecordedByName));

        var charge = await ChargeAsync(centre, centre.Data.ChargeId);
        Assert.Equal((6000, 0, 19000), (charge.PaidPiasters, charge.DiscountPiasters, charge.RemainingPiasters));

        // It owes again: the student's balance and the lists say so.
        var balance = await ReadAsync<StudentBalance>(await employee.GetAsync($"/api/students/{centre.Data.StudentId}/balance"));
        Assert.Equal((6000, 19000), (balance.PaidPiasters, balance.DuePiasters));
        Assert.Equal(4000, Assert.Single(balance.RecentPayments).RefundedPiasters);
        var list = await ReadAsync<PaymentPage>(await employee.GetAsync("/api/payments"));
        Assert.Equal((10000, 4000, 4000), (list.AmountPiasters, list.RefundedPiasters, Assert.Single(list.Items).RefundedPiasters));

        await using var db = fixture.CreateDbContext(centre.Entity);
        var entry = await db.AuditEntries.SingleAsync(a => a.CentreId == centre.Entity.Id && a.Action == AuditActions.PaymentRefunded);
        Assert.Equal((centre.ManagerId, "1"), (entry.ActorUserId, entry.EntityRef));
        using var details = JsonDocument.Parse(entry.Details!);
        Assert.Equal(4000, details.RootElement.GetProperty("amountPiasters").GetInt32());
        Assert.Equal("Missed two weeks", details.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Refunds_never_pass_what_the_payment_put_on_that_charge()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        centre.Employee.Dispose();
        var (payment, september) = (centre.Data.PaymentId, centre.Data.ChargeId);

        // Another payment on the same charge does not raise the first one's limit.
        await PayAsync(manager, centre.Data.StudentId, "2026-09-10", (september, 15000));
        Assert.Equal([ErrorCodes.ExceedsPaid], await ErrorsAsync(await RefundAsync(manager, payment, september, 10001), "amountPiasters"));

        await ReadAsync<PaymentView>(await RefundAsync(manager, payment, september, 6000));
        Assert.Equal([ErrorCodes.ExceedsPaid], await ErrorsAsync(await RefundAsync(manager, payment, september, 4001), "amountPiasters"));
        var all = await ReadAsync<PaymentView>(await RefundAsync(manager, payment, september, 4000));
        Assert.Equal((10000, 2), (all.RefundedPiasters, all.Refunds.Count));
        Assert.Equal([ErrorCodes.ExceedsPaid], await ErrorsAsync(await RefundAsync(manager, payment, september, 1), "amountPiasters"));
        Assert.Equal(15000, (await ChargeAsync(centre, september)).PaidPiasters);

        // A payment over two charges: each has its own limit, and only its own charge changes.
        var october = await OctoberChargeAsync(centre);
        var both = await PayAsync(manager, centre.Data.StudentId, "2026-10-05", (september, 10000), (october, 30000));
        Assert.Equal([ErrorCodes.ExceedsPaid], await ErrorsAsync(await RefundAsync(manager, both.Id, september, 10001, "2026-10-06"), "amountPiasters"));
        var view = await ReadAsync<PaymentView>(await RefundAsync(manager, both.Id, october, 12000, "2026-10-06"));
        Assert.Equal([(september, 0), (october, 12000)], view.Allocations.Select(a => (a.ChargeId, a.RefundedPiasters)));
        Assert.Equal((25000, 18000), ((await ChargeAsync(centre, september)).PaidPiasters, (await ChargeAsync(centre, october)).PaidPiasters));

        // The first payment never paid October.
        Assert.Equal([ErrorCodes.NotFound], await ErrorsAsync(await RefundAsync(manager, payment, october, 100, "2026-10-06"), "chargeId"));
    }

    [Fact]
    public async Task Refunds_at_the_same_moment_do_not_give_back_more_than_was_paid()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        centre.Employee.Dispose();

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 4).Select(_ => RefundAsync(manager, centre.Data.PaymentId, centre.Data.ChargeId, 6000)));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        foreach (var response in responses)
        {
            response.Dispose();
        }

        await using var db = fixture.CreateDbContext(centre.Entity);
        Assert.Equal(6000, await db.Refunds.SumAsync(r => r.AmountPiasters));
        Assert.Equal(4000, (await ChargeAsync(centre, centre.Data.ChargeId)).PaidPiasters);
    }

    [Fact]
    public async Task What_is_left_can_become_a_discount_so_nothing_is_owed()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        centre.Employee.Dispose();

        // 250 with 100 paid: giving 40 back and writing off the rest leaves 60 paid and 190 off.
        var view = await ReadAsync<PaymentView>(
            await RefundAsync(manager, centre.Data.PaymentId, centre.Data.ChargeId, 4000, reason: "Closed early", discount: true));
        Assert.Equal(0, Assert.Single(view.Allocations).ChargeRemainingPiasters);
        var charge = await ChargeAsync(centre, centre.Data.ChargeId);
        Assert.Equal((6000, 19000, 0, "Closed early"), (charge.PaidPiasters, charge.DiscountPiasters, charge.RemainingPiasters, charge.DiscountReason));

        // A discount given earlier keeps its reason, and grows by the next refund.
        await ReadAsync<PaymentView>(
            await RefundAsync(manager, centre.Data.PaymentId, centre.Data.ChargeId, 1000, reason: "Another", discount: true));
        charge = await ChargeAsync(centre, centre.Data.ChargeId);
        Assert.Equal((5000, 20000, 0, "Closed early"), (charge.PaidPiasters, charge.DiscountPiasters, charge.RemainingPiasters, charge.DiscountReason));

        await using var db = fixture.CreateDbContext(centre.Entity);
        Assert.Equal(2, await db.AuditEntries.CountAsync(a => a.CentreId == centre.Entity.Id && a.Action == AuditActions.ChargeDiscountSet));
    }

    [Fact]
    public async Task Wrong_input_is_refused_and_changes_nothing()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        centre.Employee.Dispose();
        var (payment, charge) = (centre.Data.PaymentId, centre.Data.ChargeId);
        var tomorrow = new CentreClock(TimeProvider.System).Today.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal([ErrorCodes.Required], await ErrorsAsync(await RefundAsync(manager, payment, charge, 100, reason: "  "), "reason"));
        Assert.Equal([ErrorCodes.TooLong], await ErrorsAsync(await RefundAsync(manager, payment, charge, 100, reason: new string('x', 201)), "reason"));
        Assert.Equal([ErrorCodes.OutOfRange], await ErrorsAsync(await RefundAsync(manager, payment, charge, 0), "amountPiasters"));
        Assert.Equal([ErrorCodes.OutOfRange], await ErrorsAsync(await RefundAsync(manager, payment, charge, -100), "amountPiasters"));
        Assert.Equal([ErrorCodes.OutOfRange], await ErrorsAsync(await RefundAsync(manager, payment, charge, 100, method: 9), "method"));
        Assert.Equal([ErrorCodes.InFuture], await ErrorsAsync(await RefundAsync(manager, payment, charge, 100, tomorrow), "refundedOn"));
        Assert.Equal([ErrorCodes.BeforePayment], await ErrorsAsync(await RefundAsync(manager, payment, charge, 100, "2026-09-02"), "refundedOn"));
        using (var missing = await RefundAsync(manager, 987654321, charge, 100))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        await using var db = fixture.CreateDbContext(centre.Entity);
        Assert.False(await db.Refunds.AnyAsync());
        Assert.Equal(10000, (await ChargeAsync(centre, charge)).PaidPiasters);
    }

    [Fact]
    public async Task A_voided_payment_is_not_refunded_and_a_refunded_one_is_not_voided()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        centre.Employee.Dispose();
        var voided = await PayAsync(manager, centre.Data.StudentId, "2026-09-10", (centre.Data.ChargeId, 5000));
        await ReadAsync<PaymentView>(await manager.PostAsync($"/api/payments/{voided.Id}/void", new { reason = "Typed twice" }));
        Assert.Equal(
            [ErrorCodes.AlreadyVoided],
            await ErrorsAsync(await RefundAsync(manager, voided.Id, centre.Data.ChargeId, 100), "id", HttpStatusCode.Conflict));

        await ReadAsync<PaymentView>(await RefundAsync(manager, centre.Data.PaymentId, centre.Data.ChargeId, 100));
        Assert.Equal(
            [ErrorCodes.HasRefunds],
            await ErrorsAsync(
                await manager.PostAsync($"/api/payments/{centre.Data.PaymentId}/void", new { reason = "Mistake" }), "id", HttpStatusCode.Conflict));
        Assert.Equal(9900, (await ChargeAsync(centre, centre.Data.ChargeId)).PaidPiasters);
    }

    [Fact]
    public async Task A_closed_month_keeps_its_cash_and_its_discounts()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        centre.Employee.Dispose();
        var (payment, charge) = (centre.Data.PaymentId, centre.Data.ChargeId);
        await ReadAsync<BooksView>(await manager.PostAsync("/api/books/2026-09/close"));

        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(await RefundAsync(manager, payment, charge, 1000, "2026-09-20"), "refundedOn"));
        Assert.Equal(
            [ErrorCodes.MonthClosed],
            await ErrorsAsync(await RefundAsync(manager, payment, charge, 1000, "2026-10-02", discount: true), "discountRemainder"));

        // Money from a closed month can still go back later, on an open day.
        await ReadAsync<PaymentView>(await RefundAsync(manager, payment, charge, 1000, "2026-10-02"));
        Assert.Equal(9000, (await ChargeAsync(centre, charge)).PaidPiasters);
    }

    [Fact]
    public async Task Refunds_go_out_on_their_own_day_and_month()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, $"/api/features/{FeatureKeys.Expenses}", new { enabled = true }));
        await ReadAsync<PaymentView>(await RefundAsync(manager, centre.Data.PaymentId, centre.Data.ChargeId, 3000, "2026-09-03", method: 2));
        await ReadAsync<PaymentView>(await RefundAsync(manager, centre.Data.PaymentId, centre.Data.ChargeId, 2000, "2026-10-04"));

        // The day it was paid: 100 cash in, 30 out by another method. Employees see it as well.
        foreach (var session in new[] { manager, employee })
        {
            var day = await ReadAsync<DailyCashReport>(await session.GetAsync("/api/reports/daily?date=2026-09-03"));
            Assert.Equal((10000, 3000, 7000), (day.ReceivedPiasters, day.RefundedPiasters, day.NetPiasters));
            Assert.Equal((10000, 0), day.Methods.Where(m => m.Method == PaymentMethod.Cash).Select(m => (m.AmountPiasters, m.RefundedPiasters)).Single());
            Assert.Equal((0, 3000), day.Methods.Where(m => (int)m.Method == 2).Select(m => (m.AmountPiasters, m.RefundedPiasters)).Single());
            var refund = Assert.Single(day.Refunds);
            Assert.Equal((1, "Refund Student", 3000, "Refund Manager"), (refund.ReceiptNumber, refund.StudentName, refund.AmountPiasters, refund.RecordedByName));
        }

        // A day with nothing but a refund ends below zero.
        var october = await ReadAsync<DailyCashReport>(await employee.GetAsync("/api/reports/daily?date=2026-10-04"));
        Assert.Equal((0, 2000, -2000), (october.ReceivedPiasters, october.RefundedPiasters, october.NetPiasters));

        // The month: cash of the month, and the charge's own collected amount without either refund.
        var monthly = await ReadAsync<MonthlyReport>(await manager.GetAsync("/api/reports/monthly?month=2026-09"));
        Assert.Equal((10000, 3000, 5000), (monthly.CashReceivedPiasters, monthly.RefundedPiasters, monthly.CollectedPiasters));
        var next = await ReadAsync<MonthlyReport>(await manager.GetAsync("/api/reports/monthly?month=2026-10"));
        Assert.Equal((0, 2000), (next.CashReceivedPiasters, next.RefundedPiasters));

        var september = await ReadAsync<ProfitReport>(await manager.GetAsync("/api/reports/profit?month=2026-09"));
        Assert.Equal((10000, 3000, 7000), (september.CashReceivedPiasters, september.RefundedPiasters, september.NetPiasters));
        var profit = await ReadAsync<ProfitReport>(await manager.GetAsync("/api/reports/profit?month=2026-10"));
        Assert.Equal((0, 2000, -2000), (profit.CashReceivedPiasters, profit.RefundedPiasters, profit.NetPiasters));
    }

    [Fact]
    public async Task Only_managers_give_money_back()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        using (var granted = await manager.SendAsync(
            HttpMethod.Put, $"/api/users/{centre.EmployeeId}/permissions", new { permissions = StaffPermissions.All.Select(p => p.Key).ToArray() }))
        {
            Assert.Equal(HttpStatusCode.OK, granted.StatusCode);
        }

        using var response = await RefundAsync(employee, centre.Data.PaymentId, centre.Data.ChargeId, 100);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(10000, (await ChargeAsync(centre, centre.Data.ChargeId)).PaidPiasters);
    }
}
