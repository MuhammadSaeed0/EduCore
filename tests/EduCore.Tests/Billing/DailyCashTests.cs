using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Billing;
using EduCore.Domain.Expenses;
using EduCore.Domain.Payroll;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Billing;

/// <summary>
/// The daily cash report: one day's payments by who took them, and for managers what went out
/// that day. Each test creates its own centre, so the day's figures are its own.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class DailyCashTests(ApiFixture fixture)
{
    private static readonly DateOnly Day = new(2026, 3, 10);

    private sealed record Centre(int Id, string Host, BrowserSession Manager, BrowserSession Employee, int ManagerId, int EmployeeId);

    private async Task<Centre> CentreAsync()
    {
        var slug = "d" + Guid.NewGuid().ToString("N")[..12];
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
            centreId, new NewUser("Desk Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));
        var employee = TestUsers.Created(await accounts.CreateCentreUserAsync(
            centreId, new NewUser("Desk Employee", null, "01000000009", TestUsers.Password, Roles.Employee)));

        return new Centre(centreId, host, await SignInAsync(host, $"manager@{host}"), await SignInAsync(host, "01000000009"), manager.Id, employee.Id);
    }

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    /// <summary>
    /// On the day: 300 by the manager, 250 and a voided 100 by the employee, an expense of 200
    /// (and a voided one) and a payout of 500. The day before: 999 of each, which must not count.
    /// </summary>
    private async Task<int[]> SeedAsync(Centre centre)
    {
        EduCore.Domain.Centres.Centre entity;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centre.Id);
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Daily", (await FindUserAsync(centre.ManagerId))!);
        await using var context = fixture.CreateDbContext(entity);
        var at = new DateTime(2026, 3, 10, 7, 0, 0, DateTimeKind.Utc);
        Payment Pay(int number, int amount, DateOnly day, int userId, string name, int minutes, bool voided = false) => new()
        {
            ReceiptNumber = number,
            StudentId = data.StudentId,
            AmountPiasters = amount,
            PaidOn = day,
            RecordedByUserId = userId,
            RecordedByName = name,
            CreatedAtUtc = at.AddMinutes(minutes),
            VoidedAtUtc = voided ? at.AddHours(1) : null,
            VoidedByUserId = voided ? centre.ManagerId : null,
            VoidedByName = voided ? "Desk Manager" : null,
            VoidReason = voided ? "Wrong student" : null,
        };
        var payments = new[]
        {
            Pay(101, 99900, Day.AddDays(-1), centre.ManagerId, "Desk Manager", -1440),
            Pay(102, 25000, Day, centre.EmployeeId, "Desk Employee", 5),
            Pay(103, 30000, Day, centre.ManagerId, "Desk Manager", 10),
            Pay(104, 10000, Day, centre.EmployeeId, "Desk Employee", 15, voided: true),
        };
        Expense Spend(int number, int amount, DateOnly day, bool voided = false) => new()
        {
            Number = number,
            Category = ExpenseCategory.Supplies,
            AmountPiasters = amount,
            SpentOn = day,
            Description = "Paper",
            RecordedByUserId = centre.ManagerId,
            RecordedByName = "Desk Manager",
            CreatedAtUtc = at,
            VoidedAtUtc = voided ? at : null,
            VoidedByUserId = voided ? centre.ManagerId : null,
            VoidedByName = voided ? "Desk Manager" : null,
            VoidReason = voided ? "Typed twice" : null,
        };
        TeacherPayout Payout(int number, int amount, DateOnly day) => new()
        {
            Number = number,
            TeacherId = data.TeacherId,
            Month = new DateOnly(2026, 2, 1),
            AmountPiasters = amount,
            PaidOn = day,
            RecordedByUserId = centre.ManagerId,
            RecordedByName = "Desk Manager",
            CreatedAtUtc = at,
        };
        context.AddRange(payments);
        context.AddRange(Spend(101, 99900, Day.AddDays(-1)), Spend(102, 20000, Day), Spend(103, 7000, Day, voided: true));
        context.AddRange(Payout(101, 99900, Day.AddDays(-1)), Payout(102, 50000, Day));
        await context.SaveChangesAsync();
        return [.. payments.Select(p => p.Id)];
    }

    private async Task<EduCore.Infrastructure.Identity.ApplicationUser?> FindUserAsync(int id)
    {
        await using var db = fixture.CreateDbContext();
        return await db.Users.SingleOrDefaultAsync(u => u.Id == id);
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

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static Task<HttpResponseMessage> DailyAsync(BrowserSession session, string? date = "2026-03-10") =>
        session.GetAsync(date is null ? "/api/reports/daily" : $"/api/reports/daily?date={date}");

    [Fact]
    public async Task The_day_shows_what_each_person_took_and_every_receipt()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        var ids = await SeedAsync(centre);

        foreach (var session in new[] { employee, manager })
        {
            var report = await ReadAsync<DailyCashReport>(await DailyAsync(session));
            Assert.Equal((Day, 55000, 2, 1), (report.Date, report.ReceivedPiasters, report.Payments, report.VoidedPayments));
            // Largest amount first.
            Assert.Equal(
                [(centre.ManagerId, "Desk Manager", 1, 30000), (centre.EmployeeId, "Desk Employee", 1, 25000)],
                report.Recorders.Select(r => (r.UserId, r.Name, r.Payments, r.AmountPiasters)));
            // Every receipt of the day in number order, the voided one marked.
            Assert.Equal(
                [(ids[1], 102, 25000, false), (ids[2], 103, 30000, false), (ids[3], 104, 10000, true)],
                report.Receipts.Select(r => (r.Id, r.ReceiptNumber, r.AmountPiasters, r.IsVoided)));
            Assert.Equal(("Daily Student", "Desk Employee"), (report.Receipts[0].StudentName, report.Receipts[0].RecordedByName));
            // Expenses and payroll are off: nothing goes out.
            Assert.Equal(((int?)null, (int?)null, 55000), (report.ExpensesPiasters, report.PayoutsPiasters, report.NetPiasters));
        }

        // Without a date: today, which has nothing yet.
        var today = await ReadAsync<DailyCashReport>(await DailyAsync(manager, null));
        Assert.Equal((new CentreClock(TimeProvider.System).Today, 0, 0), (today.Date, today.ReceivedPiasters, today.Receipts.Count));
    }

    [Fact]
    public async Task Managers_see_what_went_out_when_those_features_are_on()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        await SeedAsync(centre);

        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/expenses", new { enabled = true }));
        var report = await ReadAsync<DailyCashReport>(await DailyAsync(manager));
        Assert.Equal(((int?)20000, (int?)null, 35000), (report.ExpensesPiasters, report.PayoutsPiasters, report.NetPiasters));

        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/teacher_payroll", new { enabled = true }));
        report = await ReadAsync<DailyCashReport>(await DailyAsync(manager));
        Assert.Equal(((int?)20000, (int?)50000, -15000), (report.ExpensesPiasters, report.PayoutsPiasters, report.NetPiasters));

        // Employees never see expenses or payouts.
        report = await ReadAsync<DailyCashReport>(await DailyAsync(employee));
        Assert.Equal(((int?)null, (int?)null, 55000), (report.ExpensesPiasters, report.PayoutsPiasters, report.NetPiasters));
    }

    [Fact]
    public async Task A_day_must_be_a_real_past_day_and_billing_must_be_on()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;

        var tomorrow = new CentreClock(TimeProvider.System).Today.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains(ErrorCodes.InFuture, await ErrorsAsync(await DailyAsync(employee, tomorrow), "date"));
        Assert.Contains(ErrorCodes.OutOfRange, await ErrorsAsync(await DailyAsync(employee, "2019-12-31"), "date"));
        Assert.Contains(ErrorCodes.OutOfRange, await ErrorsAsync(await DailyAsync(employee, "10-03-2026"), "date"));

        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/billing", new { enabled = false }));
        using var off = await DailyAsync(employee);
        Assert.Equal(HttpStatusCode.Forbidden, off.StatusCode);
    }

    [Fact]
    public async Task A_centre_never_sees_another_centres_cash()
    {
        var mine = await CentreAsync();
        var theirs = await CentreAsync();
        using var a = mine.Manager;
        using var b = theirs.Manager;
        mine.Employee.Dispose();
        theirs.Employee.Dispose();
        await SeedAsync(mine);

        var report = await ReadAsync<DailyCashReport>(await DailyAsync(b));
        Assert.Equal((0, 0, 0), (report.ReceivedPiasters, report.Receipts.Count, report.Recorders.Count));
    }
}
