using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Attendance;
using EduCore.Domain.Limits;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Alerts;

/// <summary>
/// The bell in the top bar: each rule, who sees it, and an alert staying hidden for whoever
/// dismissed it until something new is in it. Each test creates its own centre; it starts with one
/// student in one group and no limits. Facts are not cached here (Alerts:CacheSeconds is 0).
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AlertTests(ApiFixture fixture)
{
    private static readonly DateOnly Today = new CentreClock(TimeProvider.System).Today;
    private static readonly DateOnly ThisMonth = Months.Start(Today);

    private sealed record AlertGroup(int Id, string Name, int Students, int Capacity);

    private sealed record AlertLimit(string Key, string Name, int Usage, int Value);

    private sealed record Alert(
        string Kind, string Version, int Count, string[]? Names, int? InARow, DateOnly? Month, int? TotalPiasters,
        AlertGroup[]? Groups, AlertLimit[]? Limits);

    private sealed record Settings(int AbsencesInARow, int DueAfterDay);

    private sealed record Centre(EduCore.Domain.Centres.Centre Entity, string Host, CentreData Data, BrowserSession Manager, BrowserSession Employee) : IDisposable
    {
        public void Dispose()
        {
            Manager.Dispose();
            Employee.Dispose();
        }
    }

    // ---- Rules ----------------------------------------------------------------------------------

    [Fact]
    public async Task Says_nothing_when_nothing_needs_attention()
    {
        using var centre = await CentreAsync();

        Assert.Empty(await AlertsAsync(centre.Manager));
    }

    [Fact]
    public async Task Counts_the_students_absent_enough_sessions_in_a_row()
    {
        using var centre = await CentreAsync();
        var others = await StudentsAsync(centre, 2);
        await AttendAsync(centre, centre.Data.StudentId, "AAA");
        await AttendAsync(centre, others[0], "AAPA");
        await AttendAsync(centre, others[1], "AAEAA");

        var alert = Assert.Single(await AlertsAsync(centre.Manager));
        Assert.Equal(("absences", 1, 3), (alert.Kind, alert.Count, alert.InARow));
        Assert.Single(alert.Names!);

        // The centre asks for two in a row: the other two count as well.
        await SaveSettingsAsync(centre, 2, 10);
        alert = Assert.Single(await AlertsAsync(centre.Manager));
        Assert.Equal((3, 2), (alert.Count, alert.InARow));
        Assert.Equal(3, alert.Names!.Length);
    }

    [Fact]
    public async Task Last_months_absences_are_over()
    {
        using var centre = await CentreAsync();
        await AttendAsync(centre, centre.Data.StudentId, "AAA", ThisMonth.AddMonths(-1));

        Assert.Empty(await AlertsAsync(centre.Manager));
    }

    [Theory]
    [InlineData(10, 10, false)]
    [InlineData(11, 10, true)]
    [InlineData(1, 1, false)]
    [InlineData(31, 28, true)]
    public void The_money_is_late_after_the_day_the_centre_picked(int today, int afterDay, bool late) =>
        Assert.Equal(late, new EduCore.Infrastructure.Alerts.AlertSettings(3, afterDay).IsLate(new DateOnly(2026, 12, today)));

    [Fact]
    public async Task Adds_up_what_is_still_due_for_this_month()
    {
        using var centre = await CentreAsync();
        var others = await StudentsAsync(centre, 2);
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            db.AddRange(
                Charge(centre, centre.Data.StudentId, ThisMonth, 30000, paid: 10000),
                Charge(centre, others[0], ThisMonth, 30000, discount: 5000),
                Charge(centre, others[1], ThisMonth, 30000, paid: 30000),
                Charge(centre, others[1], ThisMonth.AddMonths(-1), 99900));
            await db.SaveChangesAsync();
        }

        await SaveSettingsAsync(centre, 3, 1);

        var alerts = await AlertsAsync(centre.Manager);
        if (Today.Day == 1)
        {
            Assert.Empty(alerts);
            return;
        }

        var alert = Assert.Single(alerts);
        Assert.Equal(("money_due", 2, ThisMonth, 45000), (alert.Kind, alert.Count, alert.Month, alert.TotalPiasters));
    }

    [Fact]
    public async Task Lists_the_groups_full_or_within_two_seats()
    {
        using var centre = await CentreAsync();
        await CapacityAsync(centre, 4);
        Assert.Empty(await AlertsAsync(centre.Manager));

        await CapacityAsync(centre, 3);
        var alert = Assert.Single(await AlertsAsync(centre.Manager));
        Assert.Equal(("groups", 1), (alert.Kind, alert.Count));
        var group = Assert.Single(alert.Groups!);
        Assert.Equal((centre.Data.GroupId, 1, 3), (group.Id, group.Students, group.Capacity));

        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            await db.Groups.Where(g => g.Id == centre.Data.GroupId).ExecuteUpdateAsync(s => s.SetProperty(g => g.IsActive, false));
        }

        Assert.Empty(await AlertsAsync(centre.Manager));
    }

    [Fact]
    public async Task Warns_managers_near_a_limit_of_the_plan()
    {
        using var centre = await CentreAsync();
        await StudentsAsync(centre, 7);
        await LimitAsync(centre, LimitKeys.Groups, 100);
        await LimitAsync(centre, LimitKeys.Expenses, 0);
        await LimitAsync(centre, LimitKeys.Students, 11);
        Assert.Empty(await AlertsAsync(centre.Manager));

        await LimitAsync(centre, LimitKeys.Students, 10);
        var alert = Assert.Single(await AlertsAsync(centre.Manager));
        Assert.Equal(("limits", 1), (alert.Kind, alert.Count));
        var limit = Assert.Single(alert.Limits!);
        Assert.Equal(("students", 8, 10), (limit.Key, limit.Usage, limit.Value));

        // Only managers read the limits.
        Assert.Empty(await AlertsAsync(centre.Employee));
    }

    // ---- Who sees what ---------------------------------------------------------------------------

    [Fact]
    public async Task A_switched_off_feature_takes_its_alert_with_it()
    {
        using var centre = await CentreAsync();
        await AttendAsync(centre, centre.Data.StudentId, "AAA");
        await CapacityAsync(centre, 1);
        Assert.Equal(["absences", "groups"], (await AlertsAsync(centre.Employee)).Select(a => a.Kind));

        using (var response = await centre.Manager.SendAsync(HttpMethod.Put, $"/api/features/{FeatureKeys.Attendance}", new { enabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(["groups"], (await AlertsAsync(centre.Employee)).Select(a => a.Kind));
    }

    [Fact]
    public async Task Never_shows_another_centres_alerts()
    {
        using var busy = await CentreAsync();
        using var quiet = await CentreAsync();
        await AttendAsync(busy, busy.Data.StudentId, "AAA");
        await CapacityAsync(busy, 1);

        Assert.Equal(2, (await AlertsAsync(busy.Manager)).Length);
        Assert.Empty(await AlertsAsync(quiet.Manager));
    }

    [Fact]
    public async Task Needs_a_signed_in_member_of_staff_and_a_manager_for_the_settings()
    {
        using var centre = await CentreAsync();
        using var visitor = new BrowserSession(fixture.Factory, centre.Host);
        using var signedOut = await visitor.GetAsync("/api/alerts");
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);

        using var read = await centre.Employee.GetAsync("/api/alerts/settings");
        using var write = await centre.Employee.SendAsync(HttpMethod.Put, "/api/alerts/settings", new { absencesInARow = 2, dueAfterDay = 5 });
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (read.StatusCode, write.StatusCode));
    }

    // ---- Dismissing ------------------------------------------------------------------------------

    [Fact]
    public async Task A_dismissed_alert_stays_away_until_something_new_is_in_it()
    {
        using var centre = await CentreAsync();
        var other = (await StudentsAsync(centre, 1))[0];
        await AttendAsync(centre, centre.Data.StudentId, "AAA");
        var seen = Assert.Single(await AlertsAsync(centre.Manager));

        Assert.Empty(await DismissAsync(centre.Manager, seen));
        Assert.Empty(await AlertsAsync(centre.Manager));
        // Only for the one who dismissed it.
        Assert.Single(await AlertsAsync(centre.Employee));

        await AttendAsync(centre, other, "AAA");
        var again = Assert.Single(await AlertsAsync(centre.Manager));
        Assert.Equal(2, again.Count);
        Assert.NotEqual(seen.Version, again.Version);

        Assert.Empty(await DismissAsync(centre.Manager, again));
        // A longer absence of the same student is news.
        await AttendAsync(centre, other, "A", ThisMonth.AddDays(10));
        Assert.Single(await AlertsAsync(centre.Manager));
    }

    [Fact]
    public async Task Fewer_of_the_same_is_not_news()
    {
        using var centre = await CentreAsync();
        var other = (await StudentsAsync(centre, 1))[0];
        await AttendAsync(centre, centre.Data.StudentId, "AAA");
        await AttendAsync(centre, other, "AAA");
        Assert.Empty(await DismissAsync(centre.Manager, Assert.Single(await AlertsAsync(centre.Manager))));

        await ArchiveAsync(centre, other, false);
        Assert.Empty(await AlertsAsync(centre.Manager));

        // It went away and came back: it counts as new.
        await ArchiveAsync(centre, other, true);
        Assert.Single(await AlertsAsync(centre.Manager));
    }

    [Fact]
    public async Task An_alert_that_changed_meanwhile_is_not_dismissed_unseen()
    {
        using var centre = await CentreAsync();
        var other = (await StudentsAsync(centre, 1))[0];
        await AttendAsync(centre, centre.Data.StudentId, "AAA");
        var seen = Assert.Single(await AlertsAsync(centre.Manager));
        await AttendAsync(centre, other, "AAA");

        Assert.Equal(2, Assert.Single(await DismissAsync(centre.Manager, seen)).Count);
        Assert.Single(await AlertsAsync(centre.Manager));
    }

    [Fact]
    public async Task Dismissing_twice_at_once_is_harmless()
    {
        using var centre = await CentreAsync();
        await CapacityAsync(centre, 1);
        var seen = Assert.Single(await AlertsAsync(centre.Manager));

        var answers = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => DismissAsync(centre.Manager, seen)));

        Assert.All(answers, Assert.Empty);
        await using var db = fixture.CreateDbContext(centre.Entity);
        Assert.Equal(1, await db.AlertDismissals.CountAsync());
    }

    [Fact]
    public async Task Deleting_an_employee_takes_their_dismissals_along()
    {
        using var centre = await CentreAsync();
        await CapacityAsync(centre, 1);
        await DismissAsync(centre.Employee, Assert.Single(await AlertsAsync(centre.Employee)));
        int employee;
        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            employee = await db.AlertDismissals.Select(d => d.UserId).SingleAsync();
        }

        using var response = await centre.Manager.SendAsync(HttpMethod.Delete, $"/api/users/{employee}", null);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        await using var after = fixture.CreateDbContext(centre.Entity);
        Assert.False(await after.AlertDismissals.AnyAsync());
    }

    // ---- Settings --------------------------------------------------------------------------------

    [Fact]
    public async Task The_settings_start_at_three_absences_and_day_ten_and_changes_are_recorded()
    {
        using var centre = await CentreAsync();
        Assert.Equal(new Settings(3, 10), await ReadAsync<Settings>(await centre.Manager.GetAsync("/api/alerts/settings")));

        await SaveSettingsAsync(centre, 4, 15);
        await SaveSettingsAsync(centre, 4, 15);

        Assert.Equal(new Settings(4, 15), await ReadAsync<Settings>(await centre.Manager.GetAsync("/api/alerts/settings")));
        await using var db = fixture.CreateDbContext(centre.Entity);
        var entry = await db.AuditEntries.SingleAsync(a => a.CentreId == centre.Entity.Id && a.Action == "alerts.settings_set");
        using var details = JsonDocument.Parse(entry.Details!);
        Assert.Equal((4, 15), (details.RootElement.GetProperty("absencesInARow").GetInt32(), details.RootElement.GetProperty("dueAfterDay").GetInt32()));
    }

    [Theory]
    [InlineData(1, 10, "absencesInARow")]
    [InlineData(11, 10, "absencesInARow")]
    [InlineData(3, 0, "dueAfterDay")]
    [InlineData(3, 29, "dueAfterDay")]
    public async Task The_settings_are_sensible_numbers(int absences, int day, string field)
    {
        using var centre = await CentreAsync();
        using var response = await centre.Manager.SendAsync(HttpMethod.Put, "/api/alerts/settings", new { absencesInARow = absences, dueAfterDay = day });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("out_of_range", json.RootElement.GetProperty("errors").GetProperty(field)[0].GetString());
    }

    // ---- Helpers ---------------------------------------------------------------------------------

    private static async Task<Alert[]> AlertsAsync(BrowserSession browser) =>
        await ReadAsync<Alert[]>(await browser.GetAsync("/api/alerts"));

    private static async Task<Alert[]> DismissAsync(BrowserSession browser, Alert alert) =>
        await ReadAsync<Alert[]>(await browser.PostAsync($"/api/alerts/{alert.Kind}/dismiss", new { version = alert.Version }));

    private static async Task SaveSettingsAsync(Centre centre, int absences, int day)
    {
        var saved = await ReadAsync<Settings>(
            await centre.Manager.SendAsync(HttpMethod.Put, "/api/alerts/settings", new { absencesInARow = absences, dueAfterDay = day }));
        Assert.Equal(new Settings(absences, day), saved);
    }

    /// <summary>One session a day from <paramref name="from"/>: A absent, E excused, P present.</summary>
    private async Task AttendAsync(Centre centre, int student, string days, DateOnly? from = null)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        for (var i = 0; i < days.Length; i++)
        {
            var date = (from ?? ThisMonth).AddDays(i);
            var session = await db.GroupSessions.FirstOrDefaultAsync(s => s.GroupId == centre.Data.GroupId && s.Date == date);
            if (session is null)
            {
                session = new GroupSession { GroupId = centre.Data.GroupId, Date = date };
                db.Add(session);
            }

            db.Add(new AttendanceRecord
            {
                Session = session,
                StudentId = student,
                Status = days[i] switch { 'A' => AttendanceStatus.Absent, 'E' => AttendanceStatus.Excused, _ => AttendanceStatus.Present },
            });
        }

        await db.SaveChangesAsync();
    }

    /// <summary>More students, all in the centre's group.</summary>
    private async Task<int[]> StudentsAsync(Centre centre, int count)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        var grade = await db.Students.Where(s => s.Id == centre.Data.StudentId).Select(s => s.GradeId).SingleAsync();
        var start = ThisMonth.AddMonths(-2);
        var students = Enumerable.Range(1, count)
            .Select(n => new Student { FullName = $"Alert {n}", GradeId = grade, JoinedOn = start })
            .ToArray();
        db.AddRange(students);
        db.AddRange(students.Select(s => new Enrollment { Student = s, GroupId = centre.Data.GroupId, EnrolledOn = start }));
        await db.SaveChangesAsync();
        return [.. students.Select(s => s.Id)];
    }

    private async Task ArchiveAsync(Centre centre, int student, bool active)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        await db.Students.Where(s => s.Id == student).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, active));
    }

    private async Task CapacityAsync(Centre centre, int capacity)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        await db.Groups.Where(g => g.Id == centre.Data.GroupId).ExecuteUpdateAsync(s => s.SetProperty(g => g.Capacity, capacity));
    }

    private async Task LimitAsync(Centre centre, string key, int value)
    {
        await using var db = fixture.CreateDbContext(centre.Entity);
        await db.CentreLimits.Where(l => l.Key == key).ExecuteDeleteAsync();
        db.Add(new CentreLimit { Key = key, Value = value, IsUnlimited = false, UpdatedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
    }

    private static EduCore.Domain.Billing.MonthlyCharge Charge(Centre centre, int student, DateOnly month, int amount, int discount = 0, int paid = 0) => new()
    {
        StudentId = student,
        GroupId = centre.Data.GroupId,
        Month = month,
        AmountPiasters = amount,
        DiscountPiasters = discount,
        DiscountReason = discount > 0 ? "Test" : null,
        PaidPiasters = paid,
    };

    private async Task<Centre> CentreAsync()
    {
        var slug = "a" + Guid.NewGuid().ToString("N")[..12];
        var host = slug + ".test";
        int centreId;
        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        {
            centreId = (await ReadAsync<CentreDetail>(
                await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = host, planId = Plan.FullId }),
                HttpStatusCode.Created)).Id;
        }

        ApplicationUser recorder;
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
            recorder = TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Alert Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));
            TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Alert Employee", null, "01000000006", TestUsers.Password, Roles.Employee)));
        }

        EduCore.Domain.Centres.Centre entity;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centreId);
        }

        await fixture.KeepPasswordsAsync(host);
        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Alerts", recorder);
        await using (var db = fixture.CreateDbContext(entity))
        {
            // The seeded student has been in the group since before the months these tests use.
            await db.Enrollments.ExecuteUpdateAsync(s => s.SetProperty(e => e.EnrolledOn, ThisMonth.AddMonths(-2)));
            await db.PaymentAllocations.ExecuteDeleteAsync();
            await db.MonthlyCharges.ExecuteDeleteAsync();
            await db.AttendanceRecords.ExecuteDeleteAsync();
            await db.GroupSessions.ExecuteDeleteAsync();
        }

        return new Centre(entity, host, data, await SignInAsync(host, $"manager@{host}"), await SignInAsync(host, "01000000006"));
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
}
