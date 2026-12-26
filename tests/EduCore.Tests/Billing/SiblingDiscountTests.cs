using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Billing;

/// <summary>
/// The siblings discount: a rule of the centre applied when a month's charges are made. Each test
/// uses its own month, sets the rule it needs and switches it off again.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SiblingDiscountTests(ApiFixture fixture)
{
    private const string Rule = "/api/charges/sibling-discount";

    private const string Reason = "خصم إخوة";

    private CentreData Own => fixture.Alnoor;

    private async Task<BrowserSession> SignInAsync(string login, string host = "alnoor.test")
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private Task<BrowserSession> ManagerAsync() => SignInAsync("manager@alnoor.test");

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

    private static string Mobile() => "010" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);

    private static async Task<JsonElement> SetRuleAsync(BrowserSession manager, object rule) =>
        await ReadAsync<JsonElement>(await manager.SendAsync(HttpMethod.Put, Rule, rule));

    private static object Percent(int basisPoints, bool all = false) =>
        new { kind = "Percentage", percentBasisPoints = basisPoints, allSiblings = all };

    private static object Fixed(int piasters, bool all = false) => new { kind = "Fixed", amountPiasters = piasters, allSiblings = all };

    private static readonly object Off = new { kind = (string?)null };

    private async Task<int> GroupAsync(BrowserSession manager, int fee)
    {
        var teacher = (await ReadAsync<TeacherView>(await manager.PostAsync("/api/teachers", new { fullName = Unique("Sibling Teacher") }), HttpStatusCode.Created)).Id;
        return (await ReadAsync<GroupView>(await manager.PostAsync("/api/groups", new
        {
            name = Unique("Sibling Group"), subjectId = Own.SubjectId, gradeId = Own.GradeId, teacherId = teacher, monthlyFeePiasters = fee,
        }), HttpStatusCode.Created)).Id;
    }

    private async Task<int> StudentAsync(BrowserSession manager, string? guardianPhone) =>
        (await ReadAsync<StudentView>(
            await manager.PostAsync("/api/students", new { fullName = Unique("Sibling"), gradeId = Own.GradeId, guardianPhone }),
            HttpStatusCode.Created)).Id;

    /// <summary>In the group for that month only, so other tests' months are not disturbed.</summary>
    private static async Task EnrollAsync(BrowserSession manager, int group, int student, DateOnly month)
    {
        var enrollment = await ReadAsync<EnrollmentView>(
            await manager.PostAsync($"/api/groups/{group}/enrollments", new { studentId = student, enrolledOn = month }), HttpStatusCode.Created);
        await ReadAsync<EnrollmentView>(
            await manager.PostAsync($"/api/groups/{group}/enrollments/{enrollment.Id}/end", new { leftOn = month.AddDays(20) }));
    }

    private static async Task GenerateAsync(BrowserSession manager, DateOnly month) =>
        await ReadAsync<GenerateResult>(await manager.PostAsync($"/api/charges/generate?month={Months.Format(month)}"));

    private static async Task<ChargeView> ChargeAsync(BrowserSession manager, int student, DateOnly month) =>
        Assert.Single((await ReadAsync<PagedResult<ChargeView>>(
            await manager.GetAsync($"/api/charges?studentId={student}&month={Months.Format(month)}"))).Items);

    private static async Task<int> DiscountAsync(BrowserSession manager, int student, DateOnly month) =>
        (await ChargeAsync(manager, student, month)).DiscountPiasters;

    [Fact]
    public async Task From_the_second_sibling_on_the_charge_gets_the_percentage_with_its_reason()
    {
        using var manager = await ManagerAsync();
        var month = new DateOnly(2020, 1, 1);
        var group = await GroupAsync(manager, 33_333);
        var phone = Mobile();
        var first = await StudentAsync(manager, phone);
        var second = await StudentAsync(manager, phone);
        var third = await StudentAsync(manager, phone);
        var alone = await StudentAsync(manager, Mobile());
        var noPhone = await StudentAsync(manager, null);
        foreach (var student in new[] { third, second, first, alone, noPhone })
        {
            await EnrollAsync(manager, group, student, month);
        }

        try
        {
            await SetRuleAsync(manager, Percent(1_000));
            await GenerateAsync(manager, month);

            Assert.Equal(0, await DiscountAsync(manager, first, month));
            var charge = await ChargeAsync(manager, second, month);
            Assert.Equal((33_333, 3_333, 30_000, Reason), (charge.AmountPiasters, charge.DiscountPiasters, charge.NetPiasters, charge.DiscountReason));
            Assert.Equal(3_333, await DiscountAsync(manager, third, month));
            Assert.Equal(0, await DiscountAsync(manager, alone, month));
            Assert.Equal(0, await DiscountAsync(manager, noPhone, month));
            Assert.Null((await ChargeAsync(manager, first, month)).DiscountReason);
        }
        finally
        {
            await SetRuleAsync(manager, Off);
        }
    }

    [Fact]
    public async Task To_all_siblings_a_fixed_amount_never_passes_the_fee()
    {
        using var manager = await ManagerAsync();
        var month = new DateOnly(2020, 2, 1);
        var group = await GroupAsync(manager, 30_000);
        var cheap = await GroupAsync(manager, 4_000);
        var phone = Mobile();
        var first = await StudentAsync(manager, phone);
        var second = await StudentAsync(manager, phone);
        var alone = await StudentAsync(manager, Mobile());
        await EnrollAsync(manager, group, first, month);
        await EnrollAsync(manager, cheap, second, month);
        await EnrollAsync(manager, group, alone, month);

        try
        {
            await SetRuleAsync(manager, Fixed(5_000, all: true));
            await GenerateAsync(manager, month);

            Assert.Equal(5_000, await DiscountAsync(manager, first, month));
            Assert.Equal(4_000, await DiscountAsync(manager, second, month));
            Assert.Equal(0, await DiscountAsync(manager, alone, month));
        }
        finally
        {
            await SetRuleAsync(manager, Off);
        }
    }

    [Fact]
    public async Task Making_a_month_again_ranks_the_whole_family_and_leaves_manual_discounts_alone()
    {
        using var manager = await ManagerAsync();
        var month = new DateOnly(2020, 3, 1);
        var group = await GroupAsync(manager, 20_000);
        var phone = Mobile();
        var first = await StudentAsync(manager, phone);
        var second = await StudentAsync(manager, phone);
        var third = await StudentAsync(manager, phone);
        await EnrollAsync(manager, group, first, month);
        await EnrollAsync(manager, group, second, month);

        try
        {
            await SetRuleAsync(manager, Percent(1_000));
            await GenerateAsync(manager, month);
            var charge = await ChargeAsync(manager, second, month);
            await ReadAsync<ChargeView>(await manager.SendAsync(
                HttpMethod.Put, $"/api/charges/{charge.Id}/discount", new { discountPiasters = 7_000, reason = "منحة" }));

            // Only the third is missing now; the first two still count before them.
            await EnrollAsync(manager, group, third, month);
            await GenerateAsync(manager, month);

            Assert.Equal(0, await DiscountAsync(manager, first, month));
            charge = await ChargeAsync(manager, second, month);
            Assert.Equal((7_000, "منحة"), (charge.DiscountPiasters, charge.DiscountReason));
            Assert.Equal(2_000, await DiscountAsync(manager, third, month));
        }
        finally
        {
            await SetRuleAsync(manager, Off);
        }
    }

    [Fact]
    public async Task Archived_students_and_groups_do_not_make_a_family()
    {
        using var manager = await ManagerAsync();
        var month = new DateOnly(2020, 4, 1);
        var group = await GroupAsync(manager, 20_000);
        var closed = await GroupAsync(manager, 20_000);
        var phone = Mobile();
        var archived = await StudentAsync(manager, phone);
        var inClosedGroup = await StudentAsync(manager, phone);
        var active = await StudentAsync(manager, phone);
        await EnrollAsync(manager, group, archived, month);
        await EnrollAsync(manager, closed, inClosedGroup, month);
        await EnrollAsync(manager, group, active, month);
        await ReadAsync<StudentView>(await manager.PostAsync($"/api/students/{archived}/archive"));
        await ReadAsync<GroupView>(await manager.PostAsync($"/api/groups/{closed}/archive"));

        try
        {
            await SetRuleAsync(manager, Percent(5_000, all: true));
            await GenerateAsync(manager, month);

            foreach (var student in new[] { archived, inClosedGroup, active })
            {
                Assert.Equal(0, await DiscountAsync(manager, student, month));
            }
        }
        finally
        {
            await SetRuleAsync(manager, Off);
        }
    }

    [Fact]
    public async Task A_manager_takes_a_student_out_of_the_rule_and_the_student_page_shows_the_match()
    {
        using var manager = await ManagerAsync();
        var month = Months.Start(new CentreClock(TimeProvider.System).Today);
        var group = await GroupAsync(manager, 20_000);
        var phone = Mobile();
        var ids = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            var student = await StudentAsync(manager, phone);
            ids.Add(student);
            await ReadAsync<EnrollmentView>(
                await manager.PostAsync($"/api/groups/{group}/enrollments", new { studentId = student, enrolledOn = month }), HttpStatusCode.Created);
        }

        async Task<JsonElement> NoticeAsync(int student) =>
            (await ReadAsync<JsonElement>(await manager.GetAsync($"/api/students/{student}/balance"))).GetProperty("siblingDiscount");

        // No rule: nothing to show.
        Assert.Equal(JsonValueKind.Null, (await NoticeAsync(ids[1])).ValueKind);

        try
        {
            await SetRuleAsync(manager, Percent(1_000));

            var second = await NoticeAsync(ids[1]);
            Assert.True(second.GetProperty("applies").GetBoolean());
            Assert.False(second.GetProperty("excluded").GetBoolean());
            Assert.Equal(1_000, second.GetProperty("rule").GetProperty("percentBasisPoints").GetInt32());
            Assert.Equal([ids[0], ids[2]], second.GetProperty("matched").EnumerateArray().Select(m => m.GetProperty("studentId").GetInt32()));
            Assert.False((await NoticeAsync(ids[0])).GetProperty("applies").GetBoolean());

            // Taken out: no discount for the student, who no longer counts for the others either.
            using (var set = await manager.SendAsync(HttpMethod.Put, $"/api/students/{ids[0]}/sibling-discount", new { excluded = true }))
            {
                Assert.Equal(HttpStatusCode.OK, set.StatusCode);
            }

            Assert.True((await NoticeAsync(ids[0])).GetProperty("excluded").GetBoolean());
            Assert.False((await NoticeAsync(ids[1])).GetProperty("applies").GetBoolean());
            Assert.True((await NoticeAsync(ids[2])).GetProperty("applies").GetBoolean());

            // An ordinary edit of the student leaves the switch as it is.
            await ReadAsync<StudentView>(await manager.SendAsync(
                HttpMethod.Put, $"/api/students/{ids[0]}", new { fullName = Unique("Sibling"), gradeId = Own.GradeId, guardianPhone = phone }));
            Assert.True((await NoticeAsync(ids[0])).GetProperty("excluded").GetBoolean());

            await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
            var reference = ids[0].ToString(CultureInfo.InvariantCulture);
            var entry = await db.AuditEntries.SingleAsync(e => e.Action == "charges.sibling_discount_student_set" && e.EntityRef == reference);
            Assert.Contains("true", entry.Details, StringComparison.Ordinal);
        }
        finally
        {
            await SetRuleAsync(manager, Off);
        }
    }

    [Fact]
    public async Task The_rule_is_checked_recorded_and_for_managers()
    {
        using var manager = await ManagerAsync();
        using (var employee = await SignInAsync("01000000002"))
        {
            using var read = await employee.GetAsync(Rule);
            using var write = await employee.SendAsync(HttpMethod.Put, Rule, Percent(1_000));
            using var student = await employee.SendAsync(HttpMethod.Put, "/api/students/1/sibling-discount", new { excluded = true });
            Assert.All([read, write, student], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
        }

        foreach (var bad in new[]
        {
            Percent(0), Percent(10_001), Fixed(0), Fixed(-5), Fixed(int.MaxValue),
            new { kind = "Percentage" }, new { kind = "Fixed" },
        })
        {
            using var refused = await manager.SendAsync(HttpMethod.Put, Rule, bad);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        Task<int> Entries() => db.AuditEntries.CountAsync(e => e.CentreId == fixture.Centres.Alnoor.Id && e.Action == "charges.sibling_discount_set");
        var before = await Entries();
        try
        {
            var saved = await SetRuleAsync(manager, Fixed(2_500, all: true));
            Assert.Equal(("Fixed", 2_500, true), (
                saved.GetProperty("kind").GetString(), saved.GetProperty("amountPiasters").GetInt32(), saved.GetProperty("allSiblings").GetBoolean()));
            await SetRuleAsync(manager, Fixed(2_500, all: true));
            Assert.Equal(before + 1, await Entries());

            // Another centre has its own rule (none).
            using var other = await SignInAsync("manager@mostakbal.test", "mostakbal.test");
            Assert.Equal(JsonValueKind.Null, (await ReadAsync<JsonElement>(await other.GetAsync(Rule))).GetProperty("kind").ValueKind);
        }
        finally
        {
            await SetRuleAsync(manager, Off);
        }
    }

    [Fact]
    public async Task Another_centres_student_is_not_found()
    {
        using var manager = await ManagerAsync();
        using var response = await manager.SendAsync(
            HttpMethod.Put, $"/api/students/{fixture.Mostakbal.StudentId}/sibling-discount", new { excluded = true });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
