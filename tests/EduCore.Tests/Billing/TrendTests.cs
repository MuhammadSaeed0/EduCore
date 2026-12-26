using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using EduCore.Domain.Attendance;
using EduCore.Domain.Billing;
using EduCore.Domain.Expenses;
using EduCore.Domain.Payroll;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Expenses;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Billing;

/// <summary>
/// The home page's last six months, for managers. Rows are dated from the current month backwards,
/// in a new centre each time.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class TrendTests(ApiFixture fixture)
{
    private static readonly DateOnly ThisMonth = Months.Start(new CentreClock(TimeProvider.System).Today);

    private sealed record Centre(BrowserSession Manager, BrowserSession Employee, ApplicationUser Recorder, CentreData Data, EduCore.Domain.Centres.Centre Entity);

    [Fact]
    public async Task Counts_the_money_and_attendance_of_the_last_six_months()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        await SeedMonthsAsync(centre);

        var trend = await TrendAsync(manager);

        Assert.Equal(Enumerable.Range(-5, 6).Select(i => ThisMonth.AddMonths(i)), trend.Months.Select(m => m.Month));
        // Five months ago: its first and last days count, the day before does not.
        Assert.Equal(new TrendMonth(ThisMonth.AddMonths(-5), 3000, 0, 0, 3000, 0, 0), trend.Months[0]);
        // Nothing happened: zeros, not a missing month.
        Assert.Equal(new TrendMonth(ThisMonth.AddMonths(-4), 0, 0, 0, 0, 0, 0), trend.Months[1]);
        // Voided rows are left out, and the refund comes off the month it was given in.
        Assert.Equal(new TrendMonth(ThisMonth.AddMonths(-2), 9000, 2500, 1500, 5000, 1, 3), trend.Months[3]);
        Assert.Equal(new TrendMonth(ThisMonth.AddMonths(-1), -4000, 0, 0, -4000, 0, 0), trend.Months[4]);
    }

    [Fact]
    public async Task A_month_agrees_with_the_profit_report()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        await SeedMonthsAsync(centre);

        foreach (var month in (await TrendAsync(manager)).Months)
        {
            var report = await ReadAsync<ProfitReport>(await manager.GetAsync(
                $"/api/reports/profit?month={month.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture)}"));
            Assert.Equal(
                (report.CashReceivedPiasters - report.RefundedPiasters, report.ExpensesPiasters, report.TeacherPayoutsPiasters, report.NetPiasters),
                (month.CollectedPiasters!.Value, month.ExpensesPiasters!.Value, month.PayoutsPiasters!.Value, month.NetPiasters!.Value));
        }
    }

    [Fact]
    public async Task Leaves_out_what_the_centre_has_switched_off()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        await SeedMonthsAsync(centre);

        await SwitchAsync(manager, FeatureKeys.TeacherPayroll, false);
        await SwitchAsync(manager, FeatureKeys.Attendance, false);
        Assert.Equal(new TrendMonth(ThisMonth.AddMonths(-2), 9000, 2500, null, 6500, null, null), (await TrendAsync(manager)).Months[3]);

        await SwitchAsync(manager, FeatureKeys.Expenses, false);
        Assert.Equal(new TrendMonth(ThisMonth.AddMonths(-2), 9000, null, null, 9000, null, null), (await TrendAsync(manager)).Months[3]);
    }

    [Fact]
    public async Task Is_for_managers_only()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        using var employee = centre.Employee;
        using (var granted = await manager.SendAsync(
            HttpMethod.Put, $"/api/users/{await EmployeeIdAsync(centre)}/permissions", new { permissions = StaffPermissions.All.Select(p => p.Key).ToArray() }))
        {
            Assert.Equal(HttpStatusCode.OK, granted.StatusCode);
        }

        using var response = await employee.GetAsync("/api/reports/trend");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Never_counts_another_centres_rows()
    {
        var first = await CentreAsync();
        var second = await CentreAsync();
        using var a = first.Manager;
        using var b = second.Manager;
        using var x = first.Employee;
        using var y = second.Employee;
        await SeedMonthsAsync(first);

        Assert.All((await TrendAsync(b)).Months, m => Assert.Equal(new TrendMonth(m.Month, 0, 0, 0, 0, 0, 0), m));
    }

    /// <summary>Payments, a refund, expenses, payouts and attendance around the edges of the six months.</summary>
    private async Task SeedMonthsAsync(Centre centre)
    {
        var first = ThisMonth.AddMonths(-5);
        var busy = ThisMonth.AddMonths(-2);
        await using var db = fixture.CreateDbContext(centre.Entity);
        db.AddRange(
            Payment(centre, 1, 70000, first.AddDays(-1)),
            Payment(centre, 2, 1000, first),
            Payment(centre, 3, 2000, first.AddMonths(1).AddDays(-1)),
            Payment(centre, 4, 9000, busy.AddDays(4)),
            Payment(centre, 5, 50000, busy.AddDays(5), voided: true));
        var refund = new Refund
        {
            Payment = Payment(centre, 6, 4000, first.AddDays(-2)),
            ChargeId = centre.Data.ChargeId,
            AmountPiasters = 4000,
            RefundedOn = ThisMonth.AddMonths(-1),
            Reason = "Left",
            RecordedByUserId = centre.Recorder.Id,
            RecordedByName = "Trend Manager",
        };
        db.Add(refund);
        db.AddRange(
            Expense(centre, 1, 2500, busy.AddDays(1)),
            Expense(centre, 2, 80000, busy.AddDays(1), voided: true),
            Expense(centre, 3, 600, first.AddDays(-1)));
        db.AddRange(Payout(centre, 1, 1500, busy.AddDays(9)), Payout(centre, 2, 90000, busy.AddDays(9), voided: true));

        var grade = await db.Students.Where(s => s.Id == centre.Data.StudentId).Select(s => s.GradeId).SingleAsync();
        var others = Enumerable.Range(2, 2)
            .Select(n => new EduCore.Domain.Students.Student { FullName = $"Trend {n}", GradeId = grade, JoinedOn = first })
            .ToArray();
        db.Add(new GroupSession
        {
            GroupId = centre.Data.GroupId,
            Date = busy.AddDays(2),
            Records =
            [
                new AttendanceRecord { StudentId = centre.Data.StudentId, Status = AttendanceStatus.Present },
                new AttendanceRecord { Student = others[0], Status = AttendanceStatus.Absent },
                new AttendanceRecord { Student = others[1], Status = AttendanceStatus.Excused },
            ],
        });
        db.Add(new GroupSession
        {
            GroupId = centre.Data.GroupId,
            Date = first.AddDays(-1),
            Records = [new AttendanceRecord { StudentId = centre.Data.StudentId, Status = AttendanceStatus.Present }],
        });
        await db.SaveChangesAsync();
    }

    private static Payment Payment(Centre centre, int number, int amount, DateOnly on, bool voided = false) => new()
    {
        ReceiptNumber = number,
        StudentId = centre.Data.StudentId,
        AmountPiasters = amount,
        PaidOn = on,
        RecordedByUserId = centre.Recorder.Id,
        RecordedByName = "Trend Manager",
        VoidedAtUtc = voided ? DateTime.UtcNow : null,
        VoidedByUserId = voided ? centre.Recorder.Id : null,
        VoidedByName = voided ? "Trend Manager" : null,
        VoidReason = voided ? "Typo" : null,
    };

    private static Expense Expense(Centre centre, int number, int amount, DateOnly on, bool voided = false) => new()
    {
        Number = number,
        Category = ExpenseCategory.Rent,
        AmountPiasters = amount,
        SpentOn = on,
        Description = "Rent",
        RecordedByUserId = centre.Recorder.Id,
        RecordedByName = "Trend Manager",
        VoidedAtUtc = voided ? DateTime.UtcNow : null,
        VoidedByUserId = voided ? centre.Recorder.Id : null,
        VoidedByName = voided ? "Trend Manager" : null,
        VoidReason = voided ? "Typo" : null,
    };

    private static TeacherPayout Payout(Centre centre, int number, int amount, DateOnly on, bool voided = false) => new()
    {
        Number = number,
        TeacherId = centre.Data.TeacherId,
        Month = Months.Start(on),
        AmountPiasters = amount,
        PaidOn = on,
        RecordedByUserId = centre.Recorder.Id,
        RecordedByName = "Trend Manager",
        VoidedAtUtc = voided ? DateTime.UtcNow : null,
        VoidedByUserId = voided ? centre.Recorder.Id : null,
        VoidedByName = voided ? "Trend Manager" : null,
        VoidReason = voided ? "Typo" : null,
    };

    /// <summary>A centre on the full plan with everything the trend shows switched on, and no money or attendance yet.</summary>
    private async Task<Centre> CentreAsync()
    {
        var slug = "t" + Guid.NewGuid().ToString("N")[..12];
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
                centreId, new NewUser("Trend Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));
            TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Trend Employee", null, "01000000008", TestUsers.Password, Roles.Employee)));
        }

        EduCore.Domain.Centres.Centre entity;
        ApplicationUser recorder;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centreId);
            recorder = await db.Users.SingleAsync(u => u.Email == $"manager@{host}");
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Trend", recorder);
        await using (var db = fixture.CreateDbContext(entity))
        {
            await db.PaymentAllocations.ExecuteDeleteAsync();
            await db.Payments.ExecuteDeleteAsync();
            await db.AttendanceRecords.ExecuteDeleteAsync();
            await db.GroupSessions.ExecuteDeleteAsync();
        }

        var manager = await SignInAsync(host, $"manager@{host}");
        await SwitchAsync(manager, FeatureKeys.Expenses, true);
        await SwitchAsync(manager, FeatureKeys.TeacherPayroll, true);
        return new Centre(manager, await SignInAsync(host, "01000000008"), recorder, data, entity);
    }

    private async Task<int> EmployeeIdAsync(Centre centre)
    {
        await using var db = fixture.CreateDbContext();
        return await db.Users.Where(u => u.CentreId == centre.Entity.Id && u.Id != centre.Recorder.Id).Select(u => u.Id).SingleAsync();
    }

    private static async Task SwitchAsync(BrowserSession manager, string feature, bool enabled) =>
        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, $"/api/features/{feature}", new { enabled }));

    private static async Task<TrendReport> TrendAsync(BrowserSession session) =>
        await ReadAsync<TrendReport>(await session.GetAsync("/api/reports/trend"));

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
}
