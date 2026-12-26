using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Expenses;
using EduCore.Domain.Payroll;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Expenses;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Payroll;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Billing;

/// <summary>
/// Closing months. Each test creates its own centre (full plan) with the usual sample rows: a
/// September charge of 250 with 100 paid by receipt 1 on 3 September. Expenses and payroll are on.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class BooksTests(ApiFixture fixture)
{
    private static readonly DateOnly August = new(2026, 8, 1);
    private static readonly DateOnly September = new(2026, 9, 1);

    private sealed record Centre(int Id, string Host, BrowserSession Manager, BrowserSession Employee, CentreData Data, int ExpenseId, int PayoutId);

    private async Task<Centre> CentreAsync()
    {
        var slug = "b" + Guid.NewGuid().ToString("N")[..12];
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
            TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Books Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));
            TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Books Employee", null, "01000000008", TestUsers.Password, Roles.Employee)));
        }

        EduCore.Domain.Centres.Centre entity;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centreId);
            manager = await db.Users.SingleAsync(u => u.Email == $"manager@{host}");
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Books", manager);
        var at = new DateTime(2026, 9, 10, 7, 0, 0, DateTimeKind.Utc);
        var expense = new Expense
        {
            Number = 1,
            Category = ExpenseCategory.Supplies,
            AmountPiasters = 5000,
            SpentOn = new DateOnly(2026, 9, 10),
            Description = "Paper",
            RecordedByUserId = manager.Id,
            RecordedByName = manager.FullName,
            CreatedAtUtc = at,
        };
        var payout = new TeacherPayout
        {
            Number = 1,
            TeacherId = data.TeacherId,
            Month = August,
            AmountPiasters = 7000,
            PaidOn = new DateOnly(2026, 9, 10),
            RecordedByUserId = manager.Id,
            RecordedByName = manager.FullName,
            CreatedAtUtc = at,
        };
        await using (var context = fixture.CreateDbContext(entity))
        {
            context.AddRange(expense, payout);
            await context.SaveChangesAsync();
        }

        var managerSession = await SignInAsync(host, $"manager@{host}");
        foreach (var feature in new[] { FeatureKeys.Expenses, FeatureKeys.TeacherPayroll })
        {
            await ReadAsync<FeatureState>(await managerSession.SendAsync(HttpMethod.Put, $"/api/features/{feature}", new { enabled = true }));
        }

        return new Centre(centreId, host, managerSession, await SignInAsync(host, "01000000008"), data, expense.Id, payout.Id);
    }

    private async Task<BrowserSession> SignInAsync(string host, string login, WebApplicationFactory<Program>? factory = null)
    {
        var browser = new BrowserSession(factory ?? fixture.Factory, host);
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

    private static async Task<string[]> ErrorsAsync(HttpResponseMessage response, string field, HttpStatusCode expected)
    {
        using (response)
        {
            Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static string Format(DateOnly month) => month.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    private static Task<HttpResponseMessage> CloseAsync(BrowserSession session, string month) =>
        session.PostAsync($"/api/books/{month}/close", new { });

    private static Task<HttpResponseMessage> ReopenAsync(BrowserSession session, string month, string? reason) =>
        session.PostAsync($"/api/books/{month}/reopen", new { reason });

    private static DateOnly Today => new CentreClock(TimeProvider.System).Today;

    [Fact]
    public async Task Months_close_in_order_once_they_are_over()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        var thisMonth = new DateOnly(Today.Year, Today.Month, 1);

        var books = await ReadAsync<BooksView>(await manager.GetAsync("/api/books"));
        Assert.Equal(((DateOnly?)null, (DateOnly?)null, thisMonth.AddMonths(-1), 0), (books.ClosedThrough, books.NextToClose, books.LatestClosable, books.Closed.Count));

        // The current month is not over; months must be real and not before the earliest one.
        Assert.Equal([ErrorCodes.OutOfRange], await ErrorsAsync(await CloseAsync(manager, Format(thisMonth)), "month", HttpStatusCode.BadRequest));
        Assert.Equal([ErrorCodes.OutOfRange], await ErrorsAsync(await CloseAsync(manager, "2019-12"), "month", HttpStatusCode.BadRequest));
        Assert.Equal([ErrorCodes.OutOfRange], await ErrorsAsync(await CloseAsync(manager, "August"), "month", HttpStatusCode.BadRequest));

        // The first close may be any month that is over; it locks everything before it too.
        books = await ReadAsync<BooksView>(await CloseAsync(manager, Format(August)));
        Assert.Equal(((DateOnly?)August, (DateOnly?)September), (books.ClosedThrough, books.NextToClose));

        // After that, only the next month.
        Assert.Equal([ErrorCodes.AlreadyClosed], await ErrorsAsync(await CloseAsync(manager, Format(August)), "month", HttpStatusCode.Conflict));
        Assert.Equal([ErrorCodes.AlreadyClosed], await ErrorsAsync(await CloseAsync(manager, "2026-07"), "month", HttpStatusCode.Conflict));
        Assert.Equal([ErrorCodes.NotNext], await ErrorsAsync(await CloseAsync(manager, "2026-10"), "month", HttpStatusCode.Conflict));

        books = await ReadAsync<BooksView>(await CloseAsync(manager, Format(September)));
        Assert.Equal([(September, "Books Manager"), (August, "Books Manager")], books.Closed.Select(m => (m.Month, m.ClosedByName)));
        Assert.Equal((DateOnly?)September, books.ClosedThrough);
        Assert.Equal(September < thisMonth.AddMonths(-1) ? September.AddMonths(1) : null, books.NextToClose);

        // Employees neither see nor close months.
        using (var denied = await employee.GetAsync("/api/books"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        using (var denied = await CloseAsync(employee, "2026-10"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }
    }

    [Fact]
    public async Task Only_the_latest_closed_month_reopens_and_the_reason_is_kept()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        centre.Employee.Dispose();
        await ReadAsync<BooksView>(await CloseAsync(manager, Format(August)));
        await ReadAsync<BooksView>(await CloseAsync(manager, Format(September)));

        Assert.Equal([ErrorCodes.NotLast], await ErrorsAsync(await ReopenAsync(manager, Format(August), "Typo"), "month", HttpStatusCode.Conflict));
        Assert.Equal([ErrorCodes.Required], await ErrorsAsync(await ReopenAsync(manager, Format(September), "  "), "reason", HttpStatusCode.BadRequest));
        using (var missing = await ReopenAsync(manager, "2026-10", "Typo"))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        var books = await ReadAsync<BooksView>(await ReopenAsync(manager, Format(September), "Late receipt found"));
        Assert.Equal(((DateOnly?)August, (DateOnly?)September), (books.ClosedThrough, books.NextToClose));
        Assert.Equal([August], books.Closed.Select(m => m.Month));

        // September is open again: a payment dated in it is accepted.
        await ReadAsync<PaymentView>(await PayAsync(manager, centre.Data, new DateOnly(2026, 9, 20)), HttpStatusCode.Created);

        await using var db = fixture.CreateDbContext();
        var trail = await db.AuditEntries
            .Where(e => e.CentreId == centre.Id && e.Action.StartsWith("books."))
            .OrderBy(e => e.Id)
            .Select(e => new { e.Action, e.EntityRef, e.Details })
            .ToListAsync();
        Assert.Equal(
            [(AuditActions.MonthClosed, "2026-08"), (AuditActions.MonthClosed, "2026-09"), (AuditActions.MonthReopened, "2026-09")],
            trail.Select(e => (e.Action, e.EntityRef)));
        Assert.Contains("Late receipt found", trail[^1].Details, StringComparison.Ordinal);
    }

    private static Task<HttpResponseMessage> PayAsync(BrowserSession session, CentreData data, DateOnly paidOn, int amount = 1000) =>
        session.PostAsync("/api/payments", new
        {
            studentId = data.StudentId,
            paidOn = paidOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            allocations = new[] { new { chargeId = data.ChargeId, amountPiasters = amount } },
        });

    private static Task<HttpResponseMessage> SpendAsync(BrowserSession session, DateOnly spentOn) =>
        session.PostAsync("/api/expenses", new
        {
            category = (int)ExpenseCategory.Supplies,
            amountPiasters = 3000,
            spentOn = spentOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            description = "Chalk",
        });

    private static Task<HttpResponseMessage> PayTeacherAsync(BrowserSession session, CentreData data, DateOnly month, DateOnly paidOn) =>
        session.PostAsync("/api/payroll/payouts", new
        {
            teacherId = data.TeacherId,
            month = month.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            amountPiasters = 4000,
            paidOn = paidOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        });

    [Fact]
    public async Task A_closed_month_locks_the_money_dated_in_it()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        await ReadAsync<BooksView>(await CloseAsync(manager, Format(September)));

        // Recording money dated in the closed month, or before it.
        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(await PayAsync(employee, centre.Data, new DateOnly(2026, 9, 30)), "paidOn", HttpStatusCode.BadRequest));
        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(await PayAsync(employee, centre.Data, new DateOnly(2026, 8, 20)), "paidOn", HttpStatusCode.BadRequest));
        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(await SpendAsync(manager, new DateOnly(2026, 9, 30)), "spentOn", HttpStatusCode.BadRequest));
        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(await PayTeacherAsync(manager, centre.Data, September, new DateOnly(2026, 9, 30)), "paidOn", HttpStatusCode.BadRequest));

        // Voiding money dated in it.
        var reason = new { reason = "Mistake" };
        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(await manager.PostAsync($"/api/payments/{centre.Data.PaymentId}/void", reason), "id", HttpStatusCode.Conflict));
        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(await manager.PostAsync($"/api/expenses/{centre.ExpenseId}/void", reason), "id", HttpStatusCode.Conflict));
        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(await manager.PostAsync($"/api/payroll/payouts/{centre.PayoutId}/void", reason), "id", HttpStatusCode.Conflict));

        // Changing what the month charged.
        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(await manager.PostAsync("/api/charges/generate?month=2026-09", new { }), "month", HttpStatusCode.Conflict));
        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/charges/{centre.Data.ChargeId}/discount", new { discountPiasters = 1000, reason = "Sibling" }),
            "discountPiasters", HttpStatusCode.Conflict));

        // Nothing changed.
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Payments.IgnoreQueryFilters().CountAsync(p => p.CentreId == centre.Id));
        Assert.Equal(1, await db.Expenses.IgnoreQueryFilters().CountAsync(e => e.CentreId == centre.Id && e.VoidedAtUtc == null));
        Assert.Equal(1, await db.TeacherPayouts.IgnoreQueryFilters().CountAsync(p => p.CentreId == centre.Id && p.VoidedAtUtc == null));
        var charge = await db.MonthlyCharges.IgnoreQueryFilters().SingleAsync(c => c.Id == centre.Data.ChargeId);
        Assert.Equal((0, CentreData.PaidPiasters), (charge.DiscountPiasters, charge.PaidPiasters));
    }

    [Fact]
    public async Task Money_moved_after_a_closed_month_is_still_recorded_against_it()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        await ReadAsync<BooksView>(await CloseAsync(manager, Format(September)));

        // September's unpaid charge is collected today, and the first day after the month is open.
        var today = await ReadAsync<PaymentView>(await PayAsync(employee, centre.Data, Today), HttpStatusCode.Created);
        await ReadAsync<PaymentView>(await PayAsync(employee, centre.Data, new DateOnly(2026, 10, 1)), HttpStatusCode.Created);
        await ReadAsync<PaymentView>(await manager.PostAsync($"/api/payments/{today.Id}/void", new { reason = "Typed twice" }));

        // A teacher is paid today for September; an expense on the first open day.
        await ReadAsync<PayoutView>(await PayTeacherAsync(manager, centre.Data, September, Today), HttpStatusCode.Created);
        await ReadAsync<ExpenseView>(await SpendAsync(manager, new DateOnly(2026, 10, 1)), HttpStatusCode.Created);
        await ReadAsync<GenerateResult>(await manager.PostAsync("/api/charges/generate?month=2026-10", new { }));
    }

    [Fact]
    public async Task Another_centres_closed_month_locks_nothing_here()
    {
        var mine = await CentreAsync();
        var theirs = await CentreAsync();
        using var a = mine.Manager;
        using var b = theirs.Manager;
        mine.Employee.Dispose();
        theirs.Employee.Dispose();

        await ReadAsync<BooksView>(await CloseAsync(b, Format(September)));

        var books = await ReadAsync<BooksView>(await a.GetAsync("/api/books"));
        Assert.Null(books.ClosedThrough);
        await ReadAsync<PaymentView>(await PayAsync(a, mine.Data, new DateOnly(2026, 9, 20)), HttpStatusCode.Created);
    }

    /// <summary>The app with a short wait for locks, so a held lock answers busy quickly.</summary>
    private WebApplicationFactory<Program> QuickLocks() =>
        fixture.Factory.WithWebHostBuilder(web => web.UseSetting("Locks:TimeoutMilliseconds", "200"));

    [Fact]
    public async Task Money_writes_wait_while_a_month_is_being_closed()
    {
        var centre = await CentreAsync();
        var other = await CentreAsync();
        centre.Manager.Dispose();
        centre.Employee.Dispose();
        other.Manager.Dispose();
        other.Employee.Dispose();
        await using var app = QuickLocks();
        using var manager = await SignInAsync(centre.Host, $"manager@{centre.Host}", app);
        using var otherManager = await SignInAsync(other.Host, $"manager@{other.Host}", app);

        await using (await HeldLock.TakeAsync(fixture, centre.Id, CentreLocks.Books, exclusive: true))
        {
            // Every money write in this centre waits for the close, then gives up as busy.
            var reason = new { reason = "Mistake" };
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(await PayAsync(manager, centre.Data, Today), "allocations", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(await SpendAsync(manager, Today), "id", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(await PayTeacherAsync(manager, centre.Data, September, Today), "id", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(await manager.PostAsync($"/api/payments/{centre.Data.PaymentId}/void", reason), "id", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(
                await manager.PostAsync($"/api/payments/{centre.Data.PaymentId}/refunds", new { chargeId = centre.Data.ChargeId, amountPiasters = 100, reason = "Back" }),
                "id", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(await manager.PostAsync($"/api/expenses/{centre.ExpenseId}/void", reason), "id", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(await manager.PostAsync($"/api/payroll/payouts/{centre.PayoutId}/void", reason), "id", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(await manager.PostAsync("/api/charges/generate?month=2026-10", new { }), "month", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(
                await manager.SendAsync(HttpMethod.Put, $"/api/charges/{centre.Data.ChargeId}/discount", new { discountPiasters = 1000, reason = "Sibling" }),
                "discountPiasters", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(
                await manager.SendAsync(HttpMethod.Put, $"/api/payroll/rules/{centre.Data.GroupId}", new { kind = 3, amountPiasters = 100000 }),
                "from", HttpStatusCode.Conflict));

            // Another centre does not wait.
            await ReadAsync<PaymentView>(await PayAsync(otherManager, other.Data, Today), HttpStatusCode.Created);
        }

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(1, await db.Payments.IgnoreQueryFilters().CountAsync(p => p.CentreId == centre.Id && p.VoidedAtUtc == null));
            Assert.Equal(1, await db.Expenses.IgnoreQueryFilters().CountAsync(e => e.CentreId == centre.Id && e.VoidedAtUtc == null));
            Assert.Equal(1, await db.TeacherPayouts.IgnoreQueryFilters().CountAsync(p => p.CentreId == centre.Id && p.VoidedAtUtc == null));
            Assert.Equal(0, await db.MonthlyCharges.IgnoreQueryFilters().CountAsync(c => c.CentreId == centre.Id && c.DiscountPiasters > 0));
            Assert.False(await db.GroupPayRules.IgnoreQueryFilters().AnyAsync(r => r.CentreId == centre.Id));
        }

        // Once the close is done, writes go through again.
        await ReadAsync<PaymentView>(await PayAsync(manager, centre.Data, Today), HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_month_does_not_close_or_reopen_while_money_is_being_recorded()
    {
        var centre = await CentreAsync();
        centre.Manager.Dispose();
        centre.Employee.Dispose();
        await using var app = QuickLocks();
        using var manager = await SignInAsync(centre.Host, $"manager@{centre.Host}", app);
        await ReadAsync<BooksView>(await CloseAsync(manager, Format(August)));

        await using (await HeldLock.TakeAsync(fixture, centre.Id, CentreLocks.Books, exclusive: false))
        {
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(await CloseAsync(manager, Format(September)), "month", HttpStatusCode.Conflict));
            Assert.Equal([ErrorCodes.Busy], await ErrorsAsync(await ReopenAsync(manager, Format(August), "Typo"), "month", HttpStatusCode.Conflict));

            // Money writes do not wait for each other.
            await ReadAsync<PaymentView>(await PayAsync(manager, centre.Data, Today), HttpStatusCode.Created);
        }

        var books = await ReadAsync<BooksView>(await CloseAsync(manager, Format(September)));
        Assert.Equal(September, books.ClosedThrough);
    }

    [Fact]
    public async Task A_payment_started_during_a_close_waits_and_then_finds_the_month_closed()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        centre.Employee.Dispose();
        var managerId = await fixture.CreateDbContext().Users.Where(u => u.Email == $"manager@{centre.Host}").Select(u => u.Id).SingleAsync();

        await using var close = await HeldLock.TakeAsync(fixture, centre.Id, CentreLocks.Books, exclusive: true);
        await close.Db.Database.ExecuteSqlAsync(
            $"INSERT INTO ClosedMonths (CentreId, Month, ClosedByUserId, ClosedByName, CreatedAtUtc) VALUES ({centre.Id}, {September}, {managerId}, {"Books Manager"}, {DateTime.UtcNow})");

        var payment = PayAsync(manager, centre.Data, new DateOnly(2026, 9, 20));
        await Task.Delay(500);
        Assert.False(payment.IsCompleted, "The payment should wait for the close.");

        await close.CommitAsync();
        Assert.Equal([ErrorCodes.MonthClosed], await ErrorsAsync(await payment, "paidOn", HttpStatusCode.BadRequest));
        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Payments.IgnoreQueryFilters().CountAsync(p => p.CentreId == centre.Id));
    }
}
