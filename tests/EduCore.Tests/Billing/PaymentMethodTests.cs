using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Billing;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Billing;

/// <summary>
/// How a payment was made: cash unless chosen, a reference only for other methods, shown on the
/// receipt, filtered in the list, and split in the day's and the month's received money (voided
/// receipts never count). Each test creates its own centre, so the figures are its own.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PaymentMethodTests(ApiFixture fixture)
{
    private static readonly DateOnly Day = new(2026, 4, 14);

    private sealed record Centre(int Id, BrowserSession Manager, int StudentId, int ChargeId, Domain.Centres.Centre Entity);

    private async Task<Centre> CentreAsync()
    {
        var slug = "m" + Guid.NewGuid().ToString("N")[..12];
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

        ApplicationUser manager;
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
            manager = TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Method Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));
        }

        Domain.Centres.Centre entity;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.AsNoTracking().SingleAsync(c => c.Id == centreId);
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Method", manager);
        // A charge large enough for every payment below.
        await using (var db = fixture.CreateDbContext(entity))
        {
            var charge = new MonthlyCharge { StudentId = data.StudentId, GroupId = data.GroupId, Month = new DateOnly(2026, 4, 1), AmountPiasters = 1_000_000 };
            db.MonthlyCharges.Add(charge);
            await db.SaveChangesAsync();
            data = data with { ChargeId = charge.Id };
        }

        var browser = new BrowserSession(fixture.Factory, host);
        using (var response = await browser.LoginAsync($"manager@{host}", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        return new Centre(centreId, browser, data.StudentId, data.ChargeId, entity);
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

    private static async Task<string[]> ErrorCodesAsync(HttpResponseMessage response, string field)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"Expected 400, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? [.. codes.EnumerateArray().Select(c => c.GetString()!)]
                : [];
        }
    }

    private static Task<HttpResponseMessage> PayAsync(Centre centre, int amount, object? method, string? reference = null, DateOnly? day = null) =>
        centre.Manager.PostAsync("/api/payments", new
        {
            studentId = centre.StudentId,
            paidOn = (day ?? Day).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            allocations = new[] { new { chargeId = centre.ChargeId, amountPiasters = amount } },
            method,
            reference,
        });

    private static async Task<PaymentView> PaidAsync(Centre centre, int amount, PaymentMethod? method, string? reference = null, DateOnly? day = null) =>
        await ReadAsync<PaymentView>(await PayAsync(centre, amount, (int?)method, reference, day), HttpStatusCode.Created);

    [Fact]
    public async Task Payments_from_before_methods_existed_are_cash()
    {
        var centre = await CentreAsync();
        await using var db = fixture.CreateDbContext(centre.Entity);
        // The column's default, as for every row the migration found: an insert that names no method.
        var recorder = await db.Payments.Select(p => p.RecordedByUserId).FirstAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO Payments (CentreId, ReceiptNumber, StudentId, AmountPiasters, PaidOn, RecordedByUserId, RecordedByName, CreatedAtUtc)
            VALUES ({centre.Id}, 777, {centre.StudentId}, 500, {Day}, {recorder}, N'Old', SYSUTCDATETIME())
            """);
        var old = await db.Payments.AsNoTracking().SingleAsync(p => p.ReceiptNumber == 777);
        Assert.Equal(PaymentMethod.Cash, old.Method);
        Assert.Null(old.Reference);
        // The seeded payment, saved without a method, is cash too.
        Assert.Equal(PaymentMethod.Cash, (await db.Payments.AsNoTracking().SingleAsync(p => p.ReceiptNumber == 1)).Method);
    }

    [Fact]
    public async Task A_payment_keeps_its_method_and_reference_and_both_are_checked()
    {
        var centre = await CentreAsync();
        Assert.Equal(["out_of_range"], await ErrorCodesAsync(await PayAsync(centre, 100, 9), "method"));
        Assert.Equal(["out_of_range"], await ErrorCodesAsync(await PayAsync(centre, 100, 0), "method"));
        Assert.Equal(["too_long"], await ErrorCodesAsync(await PayAsync(centre, 100, (int)PaymentMethod.Wallet, new string('x', 101)), "reference"));

        // No method is cash; a reference sent with cash is dropped.
        var plain = await PaidAsync(centre, 1000, null);
        Assert.Equal(PaymentMethod.Cash, plain.Method);
        var cash = await PaidAsync(centre, 1000, PaymentMethod.Cash, "ignored");
        Assert.Null(cash.Reference);

        var wallet = await PaidAsync(centre, 2000, PaymentMethod.Wallet, "  VF-123  ");
        var receipt = await ReadAsync<PaymentView>(await centre.Manager.GetAsync($"/api/payments/{wallet.Id}"));
        Assert.Equal((PaymentMethod.Wallet, "VF-123"), (receipt.Method, receipt.Reference));

        await using var db = fixture.CreateDbContext(centre.Entity);
        var entry = await db.AuditEntries.AsNoTracking()
            .Where(a => a.CentreId == centre.Id && a.Action == AuditActions.PaymentCreated && a.EntityRef == wallet.ReceiptNumber.ToString(CultureInfo.InvariantCulture))
            .SingleAsync();
        Assert.Contains("\"method\":2", entry.Details, StringComparison.Ordinal);
        Assert.Contains("\"reference\":\"VF-123\"", entry.Details, StringComparison.Ordinal);

        using (var voided = await centre.Manager.PostAsync($"/api/payments/{wallet.Id}/void", new { reason = "Wrong amount" }))
        {
            Assert.Equal(HttpStatusCode.OK, voided.StatusCode);
        }

        var voidEntry = await db.AuditEntries.AsNoTracking()
            .Where(a => a.CentreId == centre.Id && a.Action == AuditActions.PaymentVoided && a.EntityRef == wallet.ReceiptNumber.ToString(CultureInfo.InvariantCulture))
            .SingleAsync();
        Assert.Contains("\"method\":2", voidEntry.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_day_the_month_and_the_list_split_received_money_by_method()
    {
        var centre = await CentreAsync();
        await PaidAsync(centre, 30000, PaymentMethod.Cash);
        var wallet = await PaidAsync(centre, 20000, PaymentMethod.Wallet, "VF-1");
        var voided = await PaidAsync(centre, 5000, PaymentMethod.Wallet);
        await PaidAsync(centre, 10000, PaymentMethod.InstaPay, "IP-7");
        // Another day of the same month: in the month's split, not the day's.
        await PaidAsync(centre, 99900, PaymentMethod.BankTransfer, "TR-9", Day.AddDays(-1));
        using (var response = await centre.Manager.PostAsync($"/api/payments/{voided.Id}/void", new { reason = "Typed twice" }))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        static (PaymentMethod, int, int)[] Split(IEnumerable<MethodLine> lines) => [.. lines.Select(l => (l.Method, l.Payments, l.AmountPiasters))];

        var day = await ReadAsync<DailyCashReport>(await centre.Manager.GetAsync($"/api/reports/daily?date={Day:yyyy-MM-dd}"));
        Assert.Equal(60000, day.ReceivedPiasters);
        Assert.Equal(
            [(PaymentMethod.Cash, 1, 30000), (PaymentMethod.Wallet, 1, 20000), (PaymentMethod.InstaPay, 1, 10000), (PaymentMethod.BankTransfer, 0, 0), (PaymentMethod.Other, 0, 0)],
            Split(day.Methods));
        Assert.Equal(PaymentMethod.Wallet, day.Receipts.Single(r => r.Id == wallet.Id).Method);

        var month = await ReadAsync<MonthlyReport>(await centre.Manager.GetAsync("/api/reports/monthly?month=2026-04"));
        Assert.Equal(159900, month.CashReceivedPiasters);
        Assert.Equal(
            [(PaymentMethod.Cash, 1, 30000), (PaymentMethod.Wallet, 1, 20000), (PaymentMethod.InstaPay, 1, 10000), (PaymentMethod.BankTransfer, 1, 99900), (PaymentMethod.Other, 0, 0)],
            Split(month.Methods));
        Assert.Equal(month.CashReceivedPiasters, month.Methods.Sum(m => m.AmountPiasters));

        // The list filtered by method: the voided one is listed but not counted.
        var wallets = await ReadAsync<PaymentPage>(await centre.Manager.GetAsync("/api/payments?method=2"));
        Assert.Equal([voided.Id, wallet.Id], wallets.Items.Select(p => p.Id));
        Assert.All(wallets.Items, p => Assert.Equal(PaymentMethod.Wallet, p.Method));
        Assert.Equal(20000, wallets.AmountPiasters);
        Assert.Equal(["out_of_range"], await ErrorCodesAsync(await centre.Manager.GetAsync("/api/payments?method=6"), "method"));

        // Another centre's lists and days never show these.
        using var alnoor = new BrowserSession(fixture.Factory, "alnoor.test");
        using (var login = await alnoor.LoginAsync("manager@alnoor.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        var theirs = await ReadAsync<PaymentPage>(await alnoor.GetAsync("/api/payments?method=2&pageSize=200"));
        Assert.DoesNotContain(theirs.Items, p => p.Id == wallet.Id || p.Id == voided.Id);
        var theirDay = await ReadAsync<DailyCashReport>(await alnoor.GetAsync($"/api/reports/daily?date={Day:yyyy-MM-dd}"));
        Assert.DoesNotContain(theirDay.Receipts, r => r.Id == wallet.Id);
    }
}
