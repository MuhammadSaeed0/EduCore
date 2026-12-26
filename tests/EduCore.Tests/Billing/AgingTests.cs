using System.Net;
using System.Net.Http.Json;
using EduCore.Domain.Academics;
using EduCore.Domain.Billing;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Billing;

/// <summary>
/// What is owed by age. The charges are dated relative to this month (the app runs on the real
/// clock), in a centre of the test's own so the totals are exact.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class AgingTests(ApiFixture fixture)
{
    private static readonly DateOnly ThisMonth = Months.Start(new CentreClock(TimeProvider.System).Today);

    private sealed record Seeded(BrowserSession Manager, int Ahmed, int Bassem, int Karim, int Paid);

    private async Task<Seeded> SeedAsync()
    {
        var slug = "a" + Guid.NewGuid().ToString("N")[..12];
        var host = slug + ".test";
        int centreId;
        using (var admin = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost))
        {
            using (var login = await admin.LoginAsync("admin@platform.test", TestUsers.Password))
            {
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            }

            using var created = await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = host, planId = Plan.BasicId });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            centreId = (await created.Content.ReadFromJsonAsync<CentreDetail>())!.Id;
            using var manager = await admin.PostAsync($"/api/platform/centres/{centreId}/managers", new { fullName = "Aging Manager", email = $"manager@{host}", password = TestUsers.Password });
            Assert.Equal(HttpStatusCode.Created, manager.StatusCode);
        }

        EduCore.Domain.Centres.Centre centre;
        await using (var global = fixture.CreateDbContext())
        {
            centre = await global.Centres.SingleAsync(c => c.Id == centreId);
        }

        await using var db = fixture.CreateDbContext(centre);
        var grade = await db.Grades.OrderBy(g => g.SortOrder).FirstAsync();
        var subject = await db.Subjects.OrderBy(s => s.Name).FirstAsync();
        var group = new Group { Name = "Aging Group", Subject = subject, Grade = grade, Teacher = new Teacher { FullName = "Aging Teacher" }, MonthlyFeePiasters = 20000 };
        Student New(string name) => new() { FullName = name, Grade = grade, JoinedOn = new DateOnly(2020, 1, 1) };
        var ahmed = New("Aging Ahmed");
        var bassem = New("Aging Bassem");
        var karim = New("Aging Karim");
        var paid = New("Aging Paid");
        MonthlyCharge Charge(Student s, int monthsAgo, int amount, int discount = 0, int paidPiasters = 0) => new()
        {
            Student = s, Group = group, Month = ThisMonth.AddMonths(-monthsAgo), AmountPiasters = amount, DiscountPiasters = discount, PaidPiasters = paidPiasters,
        };
        db.AddRange(
            Charge(ahmed, 0, 20000),
            Charge(ahmed, 1, 20000, paidPiasters: 5000),
            Charge(bassem, 2, 20000, discount: 5000),
            Charge(bassem, 3, 10000),
            Charge(bassem, 7, 10000),
            Charge(karim, 1, 30000),
            Charge(paid, 0, 20000, paidPiasters: 20000),
            Charge(paid, -1, 20000)); // next month's, generated early: not due yet
        await db.SaveChangesAsync();

        await fixture.KeepPasswordsAsync(host);
        var session = new BrowserSession(fixture.Factory, host);
        using (var login = await session.LoginAsync($"manager@{host}", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        return new Seeded(session, ahmed.Id, bassem.Id, karim.Id, paid.Id);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"Got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            return (await response.Content.ReadFromJsonAsync<T>())!;
        }
    }

    [Fact]
    public async Task The_totals_split_what_is_owed_by_how_old_it_is()
    {
        var seeded = await SeedAsync();
        using var manager = seeded.Manager;

        var aging = await ReadAsync<AgingSummary>(await manager.GetAsync("/api/reports/overdue/aging"));
        Assert.Equal((ThisMonth, 3, 100000), (aging.Month, aging.Students, aging.RemainingPiasters));
        Assert.Equal(
            [new AgingBucket(0, 1, 20000), new AgingBucket(1, 2, 45000), new AgingBucket(2, 1, 15000), new AgingBucket(3, 1, 20000)],
            aging.Buckets);
    }

    [Fact]
    public async Task Each_student_shows_what_they_owe_by_age_and_the_list_can_keep_only_old_debts()
    {
        var seeded = await SeedAsync();
        using var manager = seeded.Manager;

        var all = await ReadAsync<PagedResult<OverdueItem>>(await manager.GetAsync("/api/reports/overdue"));
        Assert.Equal(
            [
                (seeded.Ahmed, 35000, 20000, 15000, 0, 0),
                (seeded.Bassem, 35000, 0, 0, 15000, 20000),
                (seeded.Karim, 30000, 0, 30000, 0, 0),
            ],
            all.Items.Select(o => (o.StudentId, o.RemainingPiasters, o.ThisMonthPiasters, o.OneMonthLatePiasters, o.TwoMonthsLatePiasters, o.OlderPiasters)));
        Assert.Equal((3, ThisMonth.AddMonths(-7)), (all.Items[1].Months, all.Items[1].OldestMonth));

        async Task<int[]> AtLeastAsync(string minAge) =>
            [.. (await ReadAsync<PagedResult<OverdueItem>>(await manager.GetAsync($"/api/reports/overdue?minAge={minAge}"))).Items.Select(o => o.StudentId)];
        Assert.Equal([seeded.Ahmed, seeded.Bassem, seeded.Karim], await AtLeastAsync("1"));
        Assert.Equal([seeded.Bassem], await AtLeastAsync("2"));
        Assert.Equal([seeded.Bassem], await AtLeastAsync("3"));
        Assert.Equal([seeded.Bassem], await AtLeastAsync("9"));
        Assert.Equal(3, (await ReadAsync<PagedResult<OverdueItem>>(await manager.GetAsync("/api/reports/overdue?minAge=-4"))).Total);
    }
}
