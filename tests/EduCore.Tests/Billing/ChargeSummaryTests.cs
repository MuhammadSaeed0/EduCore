using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using EduCore.Domain.Billing;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Billing;

/// <summary>
/// The charges page: totals over every charge the filters match (not only the page shown), and
/// a search box by name or any part of the student's or guardian's phone. Another centre's
/// charges never count or show.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ChargeSummaryTests(ApiFixture fixture)
{
    // Months nothing else writes, so the totals are exactly this test's charges.
    private const string TotalsMonth = "2003-04";
    private const string SearchMonth = "2003-05";

    private async Task<BrowserSession> SignInAsync(string host, string login)
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private Task<BrowserSession> ManagerAsync() => SignInAsync("alnoor.test", "manager@alnoor.test");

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

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private static string Mobile(string prefix) => prefix + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);

    private static async Task<StudentView> StudentAsync(BrowserSession manager, int gradeId, string name, string? phone = null, string? guardianPhone = null) =>
        await ReadAsync<StudentView>(
            await manager.PostAsync("/api/students", new { fullName = name, gradeId, phone, guardianPhone, guardianName = guardianPhone is null ? null : "Summary Guardian" }),
            HttpStatusCode.Created);

    private static async Task<int> GroupAsync(BrowserSession manager, CentreData centre) =>
        (await ReadAsync<GroupView>(await manager.PostAsync("/api/groups", new
        {
            name = Unique("Summary Group"),
            subjectId = centre.SubjectId,
            gradeId = centre.GradeId,
            teacherId = centre.TeacherId,
            monthlyFeePiasters = 50000,
        }), HttpStatusCode.Created)).Id;

    /// <summary>Charges written directly, so no other student's month is generated.</summary>
    private async Task ChargeAsync(Domain.Centres.Centre centre, int studentId, int groupId, string month, int amount, int discount = 0, int paid = 0)
    {
        await using var db = fixture.CreateDbContext(centre);
        db.MonthlyCharges.Add(new MonthlyCharge
        {
            StudentId = studentId,
            GroupId = groupId,
            Month = DateOnly.ParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture),
            AmountPiasters = amount,
            DiscountPiasters = discount,
            PaidPiasters = paid,
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private static async Task<ChargePage> ListAsync(BrowserSession browser, string query) =>
        await ReadAsync<ChargePage>(await browser.GetAsync($"/api/charges?{query}"));

    /// <summary>Letters only, so the search box reads it as a name and never as a phone.</summary>
    private static string LetterTag() => string.Concat(Guid.NewGuid().ToString("N")[..6].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))));

    [Fact]
    public async Task The_summary_counts_every_matching_charge_and_only_this_centres()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager, fixture.Alnoor);
        var paid = await StudentAsync(manager, fixture.Alnoor.GradeId, Unique("Summary Paid"));
        var part = await StudentAsync(manager, fixture.Alnoor.GradeId, Unique("Summary Part"));
        var none = await StudentAsync(manager, fixture.Alnoor.GradeId, Unique("Summary None"));
        await ChargeAsync(fixture.Centres.Alnoor, paid.Id, group, TotalsMonth, 50000, discount: 10000, paid: 40000);
        await ChargeAsync(fixture.Centres.Alnoor, part.Id, group, TotalsMonth, 50000, paid: 20000);
        await ChargeAsync(fixture.Centres.Alnoor, none.Id, group, TotalsMonth, 30000);

        // Another centre's charge in the same month must not count.
        using var mostakbal = await SignInAsync("mostakbal.test", "manager@mostakbal.test");
        var otherGroup = await GroupAsync(mostakbal, fixture.Mostakbal);
        var other = await StudentAsync(mostakbal, fixture.Mostakbal.GradeId, Unique("Summary Other"));
        await ChargeAsync(fixture.Centres.Mostakbal, other.Id, otherGroup, TotalsMonth, 99900, paid: 11100);

        // One row per page, but the totals cover all three.
        var all = await ListAsync(manager, $"month={TotalsMonth}&pageSize=1");
        Assert.Single(all.Items);
        Assert.Equal(3, all.Total);
        Assert.Equal(new ChargeSummary(3, 130000, 10000, 120000, 60000, 60000), all.Summary);

        var unpaid = await ListAsync(manager, $"month={TotalsMonth}&status=Unpaid");
        Assert.Equal(new ChargeSummary(2, 80000, 0, 80000, 20000, 60000), unpaid.Summary);
        var settled = await ListAsync(manager, $"month={TotalsMonth}&status=Paid&groupId={group}");
        Assert.Equal(new ChargeSummary(1, 50000, 10000, 40000, 40000, 0), settled.Summary);

        var theirs = await ListAsync(mostakbal, $"month={TotalsMonth}");
        Assert.Equal(new ChargeSummary(1, 99900, 0, 99900, 11100, 88800), theirs.Summary);

        // A month with nothing: zeros, not an error.
        var empty = await ListAsync(manager, "month=2003-01");
        Assert.Empty(empty.Items);
        Assert.Equal(new ChargeSummary(0, 0, 0, 0, 0, 0), empty.Summary);
    }

    [Fact]
    public async Task Search_finds_a_name_or_any_part_of_a_phone_and_narrows_the_summary()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager, fixture.Alnoor);
        var tag = LetterTag();
        var guardianPhone = Mobile("010");
        var studentPhone = Mobile("012");
        var byGuardian = await StudentAsync(manager, fixture.Alnoor.GradeId, $"Search Guardian {tag}", guardianPhone: guardianPhone);
        var byOwn = await StudentAsync(manager, fixture.Alnoor.GradeId, $"Search Own {tag}", phone: studentPhone);
        var bystander = await StudentAsync(manager, fixture.Alnoor.GradeId, Unique("Search Bystander"));
        await ChargeAsync(fixture.Centres.Alnoor, byGuardian.Id, group, SearchMonth, 40000, paid: 15000);
        await ChargeAsync(fixture.Centres.Alnoor, byOwn.Id, group, SearchMonth, 30000, discount: 5000);
        await ChargeAsync(fixture.Centres.Alnoor, bystander.Id, group, SearchMonth, 20000);

        // Part of the name, any case.
        var named = await ListAsync(manager, $"month={SearchMonth}&search={Uri.EscapeDataString(tag.ToUpperInvariant())}");
        Assert.Equal([byGuardian.Id, byOwn.Id], named.Items.Select(c => c.StudentId).Order().ToArray());
        Assert.Equal(new ChargeSummary(2, 70000, 5000, 65000, 15000, 50000), named.Summary);

        // The middle of the guardian's phone, typed with spaces and +20.
        var middle = guardianPhone[3..9];
        var guardian = await ListAsync(manager, $"month={SearchMonth}&search={Uri.EscapeDataString($"{middle[..3]} {middle[3..]}")}");
        Assert.Equal([byGuardian.Id], guardian.Items.Select(c => c.StudentId).ToArray());
        Assert.Equal(new ChargeSummary(1, 40000, 0, 40000, 15000, 25000), guardian.Summary);
        var international = await ListAsync(manager, $"month={SearchMonth}&search={Uri.EscapeDataString("+20" + studentPhone[1..])}");
        Assert.Equal([byOwn.Id], international.Items.Select(c => c.StudentId).ToArray());

        // Search works with the other filters.
        var unpaid = await ListAsync(manager, $"month={SearchMonth}&status=Unpaid&groupId={group}&search={tag}");
        Assert.Equal(2, unpaid.Total);
        var otherGroup = await ListAsync(manager, $"month={SearchMonth}&groupId={fixture.Alnoor.GroupId}&search={tag}");
        Assert.Empty(otherGroup.Items);

        // Wildcards are literal.
        Assert.Empty((await ListAsync(manager, $"month={SearchMonth}&search=%25")).Items);

        // Another centre's student is never found from here.
        using var mostakbal = await SignInAsync("mostakbal.test", "manager@mostakbal.test");
        var theirGroup = await GroupAsync(mostakbal, fixture.Mostakbal);
        var theirs = await StudentAsync(mostakbal, fixture.Mostakbal.GradeId, $"Search Theirs {tag}", guardianPhone: Mobile("011"));
        await ChargeAsync(fixture.Centres.Mostakbal, theirs.Id, theirGroup, SearchMonth, 10000);
        var again = await ListAsync(manager, $"month={SearchMonth}&search={tag}");
        Assert.Equal(2, again.Total);
        Assert.DoesNotContain(again.Items, c => c.StudentId == theirs.Id);
        Assert.Equal(1, (await ListAsync(mostakbal, $"month={SearchMonth}&search={tag}")).Total);
    }
}
