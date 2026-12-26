using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Academics;
using EduCore.Domain.Attendance;
using EduCore.Domain.Payroll;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Expenses;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Payroll;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Payroll;

/// <summary>
/// Teacher pay (full plan, managers only): a rule per group, the month's statement from those
/// rules, and payouts that are stored as paid, voided with a reason, audited and taken off the
/// profit. Each test creates its own centre, so the shared centres keep the feature off.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PayrollTests(ApiFixture fixture)
{
    private const string September = "2026-09";

    private sealed record Centre(int Id, string Host, BrowserSession Manager);

    /// <summary>
    /// The usual data (group A of teacher 1: a session and a September charge with 100 EGP
    /// collected) plus group B of teacher 2 with three September sessions and no charges, group C
    /// of teacher 1 with one session, and group D with nothing in September.
    /// </summary>
    private sealed record Data(int Teacher1, int Teacher2, int GroupA, int GroupB, int GroupC, int GroupD);

    private async Task<BrowserSession> AdminAsync()
    {
        var browser = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync("admin@platform.test", TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private async Task<Centre> CentreAsync(int planId = Plan.FullId, bool payroll = true)
    {
        using var admin = await AdminAsync();
        var slug = "p" + Guid.NewGuid().ToString("N")[..12];
        var detail = await ReadAsync<CentreDetail>(
            await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = slug + ".test", planId }),
            HttpStatusCode.Created);
        var email = $"manager@{slug}.test";
        await ReadAsync<ManagerView>(
            await admin.PostAsync($"/api/platform/centres/{detail.Id}/managers", new { fullName = "Pay Manager", email, password = TestUsers.Password }),
            HttpStatusCode.Created);

        await fixture.KeepPasswordsAsync(slug + ".test");
        var manager = new BrowserSession(fixture.Factory, slug + ".test");
        using (var login = await manager.LoginAsync(email, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        if (payroll)
        {
            await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/teacher_payroll", new { enabled = true }));
        }

        return new Centre(detail.Id, slug + ".test", manager);
    }

    private async Task<Data> SeedAsync(Centre centre)
    {
        EduCore.Domain.Centres.Centre entity;
        EduCore.Infrastructure.Identity.ApplicationUser recorder;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centre.Id);
            recorder = await db.Users.SingleAsync(u => u.CentreId == centre.Id);
        }

        var seeded = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Pay", recorder);
        await using (var db = fixture.CreateDbContext(entity))
        {
            var groupA = await db.Groups.SingleAsync(g => g.Id == seeded.GroupId);
            var teacher2 = new Teacher { FullName = "Teacher Two" };
            Group New(string name, Teacher? teacher = null, int? teacherId = null) => new()
            {
                Name = name,
                SubjectId = groupA.SubjectId,
                GradeId = groupA.GradeId,
                Teacher = teacher,
                TeacherId = teacherId ?? 0,
                MonthlyFeePiasters = 10000,
            };
            var groupB = New("B Group", teacher2);
            var groupC = New("C Group", teacherId: seeded.TeacherId);
            var groupD = New("D Group", teacherId: seeded.TeacherId);
            db.AddRange(teacher2, groupB, groupC, groupD,
                new GroupSession { Group = groupB, Date = new DateOnly(2026, 9, 1) },
                new GroupSession { Group = groupB, Date = new DateOnly(2026, 9, 15) },
                new GroupSession { Group = groupB, Date = new DateOnly(2026, 9, 30) },
                new GroupSession { Group = groupB, Date = new DateOnly(2026, 10, 1) },
                new GroupSession { Group = groupC, Date = new DateOnly(2026, 9, 8) },
                new GroupSession { Group = groupD, Date = new DateOnly(2026, 8, 31) });
            await db.SaveChangesAsync();
            return new Data(seeded.TeacherId, teacher2.Id, seeded.GroupId, groupB.Id, groupC.Id, groupD.Id);
        }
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

    /// <summary>Sets a rule from a month on: by default from January, so it covers the seeded months.</summary>
    private static Task<HttpResponseMessage> SetRuleAsync(BrowserSession manager, int groupId, object rule, string? from = "2026-01-01")
    {
        var body = JsonSerializer.SerializeToNode(rule)!.AsObject();
        if (from is not null)
        {
            body["from"] = from;
        }

        return manager.SendAsync(HttpMethod.Put, $"/api/payroll/rules/{groupId}", body);
    }

    private static async Task<GroupPayRuleItem> RuleAtAsync(BrowserSession manager, int groupId, string month) =>
        (await ReadAsync<List<GroupPayRuleItem>>(await manager.GetAsync($"/api/payroll/rules?month={month}"))).Single(r => r.GroupId == groupId);

    private static Task<HttpResponseMessage> PayAsync(BrowserSession manager, int teacherId, int amount, string month = "2026-09-01", string? paidOn = "2026-09-28", string? notes = null) =>
        manager.PostAsync("/api/payroll/payouts", new { teacherId, month, amountPiasters = amount, paidOn, notes });

    private static async Task<PayrollStatement> StatementAsync(BrowserSession manager, string month = September) =>
        await ReadAsync<PayrollStatement>(await manager.GetAsync($"/api/payroll?month={month}"));

    [Fact]
    public async Task A_manager_sets_and_removes_a_rule_per_group()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);

        var rules = await ReadAsync<List<GroupPayRuleItem>>(await manager.GetAsync("/api/payroll/rules"));
        Assert.Equal([data.GroupC, data.GroupD, data.GroupA, data.GroupB], rules.Select(r => r.GroupId));
        Assert.All(rules, r => Assert.Null(r.Rule));

        var share = await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 1, percentBasisPoints = 7000 }));
        Assert.Equal(new PayRuleView(PayKind.Percentage, 7000, null), share.Rule);
        // Values that do not belong to the kind are dropped.
        var perSession = await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupB, new { kind = 2, amountPiasters = 15000, percentBasisPoints = 50 }));
        Assert.Equal(new PayRuleView(PayKind.PerSession, null, 15000), perSession.Rule);

        // Changing a rule updates the same row.
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 3, amountPiasters = 300000 }));
        rules = await ReadAsync<List<GroupPayRuleItem>>(await manager.GetAsync("/api/payroll/rules"));
        Assert.Equal(new PayRuleView(PayKind.FixedMonthly, null, 300000), rules.Single(r => r.GroupId == data.GroupA).Rule);
        Assert.Equal("Teacher Two", rules.Single(r => r.GroupId == data.GroupB).TeacherName);

        var removed = await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = (int?)null }));
        Assert.Null(removed.Rule);
        rules = await ReadAsync<List<GroupPayRuleItem>>(await manager.GetAsync("/api/payroll/rules"));
        Assert.Null(rules.Single(r => r.GroupId == data.GroupA).Rule);

        using (var missing = await SetRuleAsync(manager, 999999, new { kind = 3, amountPiasters = 1 }))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=payroll"));
        Assert.Equal(4, trail.Items.Count);
        Assert.All(trail.Items, i => Assert.Equal(AuditActions.PayRuleSet, i.Action));
        Assert.Equal(data.GroupA.ToString(System.Globalization.CultureInfo.InvariantCulture), trail.Items[0].EntityRef);
    }

    [Fact]
    public async Task A_rule_applies_from_its_month_and_earlier_months_keep_theirs()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);

        var share = await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 1, percentBasisPoints = 7000 }, "2026-09-01"));
        Assert.Equal((new DateOnly(2026, 9, 1), (DateOnly?)null), (share.From, share.NextChange));
        var fixedPay = await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 3, amountPiasters = 300000 }, "2026-11-01"));
        Assert.Equal(new PayRuleView(PayKind.FixedMonthly, null, 300000), fixedPay.Rule);
        Assert.Equal(new DateOnly(2026, 11, 1), fixedPay.From);

        // Changing September's rule again answers as of September, with November's change ahead.
        var again = await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 1, percentBasisPoints = 7000 }, "2026-09-01"));
        Assert.Equal((PayKind.Percentage, new DateOnly(2026, 9, 1), (DateOnly?)new DateOnly(2026, 11, 1)), (again.Rule!.Kind, again.From, again.NextChange));

        var august = await RuleAtAsync(manager, data.GroupA, "2026-08");
        Assert.Equal((null, null, new DateOnly(2026, 9, 1)), (august.Rule, august.From, august.NextChange));
        var october = await RuleAtAsync(manager, data.GroupA, "2026-10");
        Assert.Equal(new PayRuleView(PayKind.Percentage, 7000, null), october.Rule);
        Assert.Equal((new DateOnly(2026, 9, 1), new DateOnly(2026, 11, 1)), (october.From, october.NextChange));
        var december = await RuleAtAsync(manager, data.GroupA, "2026-12");
        Assert.Equal((PayKind.FixedMonthly, new DateOnly(2026, 11, 1), (DateOnly?)null), (december.Rule!.Kind, december.From, december.NextChange));
        // Without a month, the rules are as of this month.
        Assert.Equal(december, (await ReadAsync<List<GroupPayRuleItem>>(await manager.GetAsync("/api/payroll/rules"))).Single(r => r.GroupId == data.GroupA));

        // September's statement keeps the share. Group D (a session in August) gets a rule from
        // September, so August's statement still lists it without one.
        Assert.Equal(7000, (await StatementAsync(manager)).Teachers.Single(t => t.TeacherId == data.Teacher1).DuePiasters);
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupD, new { kind = 3, amountPiasters = 50000 }, "2026-09-01"));
        var augustStatement = await StatementAsync(manager, "2026-08");
        Assert.Equal([data.GroupD], augustStatement.GroupsWithoutRule.Select(g => g.GroupId));
        Assert.Empty(augustStatement.Teachers);

        // Removing the rule from December on leaves November's fixed amount in place.
        var removed = await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = (int?)null }, "2026-12-01"));
        Assert.Equal((null, null, null), (removed.Rule, removed.From, removed.NextChange));
        Assert.Equal(PayKind.FixedMonthly, (await RuleAtAsync(manager, data.GroupA, "2026-11")).Rule!.Kind);
        Assert.Null((await RuleAtAsync(manager, data.GroupA, "2026-12")).Rule);

        // Removing from a month with no rule before it drops the change set for that month.
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupB, new { kind = 2, amountPiasters = 100 }, "2026-10-01"));
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupB, new { kind = (int?)null }, "2026-10-01"));
        await using (var db = fixture.CreateDbContext())
        {
            Assert.False(await db.GroupPayRules.IgnoreQueryFilters().AnyAsync(r => r.GroupId == data.GroupB));
            Assert.Equal(3, await db.GroupPayRules.IgnoreQueryFilters().CountAsync(r => r.GroupId == data.GroupA));
        }

        // Without a month the rule starts this month, and the trail says from when.
        var now = await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupC, new { kind = 2, amountPiasters = 100 }, from: null));
        var thisMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        Assert.Equal(thisMonth, now.From);
        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=payroll"));
        Assert.Contains("\"from\":\"" + thisMonth.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), trail.Items[0].Details, StringComparison.Ordinal);

        Assert.Equal(["out_of_range"], await ErrorsAsync(await manager.GetAsync("/api/payroll/rules?month=2026-9"), "month"));
    }

    [Fact]
    public async Task A_change_set_ahead_can_be_cancelled_and_the_rule_before_it_carries_on()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        var thisMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        var next = thisMonth.AddMonths(1);
        string Month(DateOnly m) => m.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        Task<HttpResponseMessage> CancelAsync(int groupId, string month) => manager.SendAsync(HttpMethod.Delete, $"/api/payroll/rules/{groupId}/{month}", null);

        // Another group with a change the same month: cancelling group A's must leave it alone.
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupB, new { kind = 1, percentBasisPoints = 5000 }));
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupB, new { kind = 2, amountPiasters = 4000 }, Month(next) + "-01"));
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 1, percentBasisPoints = 7000 }));
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 3, amountPiasters = 300000 }, Month(thisMonth) + "-01"));
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 2, amountPiasters = 5000 }, Month(next) + "-01"));
        Assert.Equal(next, (await RuleAtAsync(manager, data.GroupA, Month(thisMonth))).NextChange);

        // This month and earlier are history: only a change ahead can be cancelled.
        Assert.Equal(["out_of_range"], await ErrorsAsync(await CancelAsync(data.GroupA, Month(thisMonth)), "from"));
        Assert.Equal(["out_of_range"], await ErrorsAsync(await CancelAsync(data.GroupA, "2026-01"), "from"));
        Assert.Equal(["out_of_range"], await ErrorsAsync(await CancelAsync(data.GroupA, "2026-13"), "from"));

        var item = await ReadAsync<GroupPayRuleItem>(await CancelAsync(data.GroupA, Month(next)));
        Assert.Equal((new PayRuleView(PayKind.FixedMonthly, null, 300000), (DateOnly?)thisMonth, (DateOnly?)null), (item.Rule, item.From, item.NextChange));
        Assert.Equal(PayKind.FixedMonthly, (await RuleAtAsync(manager, data.GroupA, Month(next))).Rule!.Kind);
        Assert.Equal(next, (await RuleAtAsync(manager, data.GroupB, Month(thisMonth))).NextChange);
        Assert.Equal(PayKind.PerSession, (await RuleAtAsync(manager, data.GroupB, Month(next))).Rule!.Kind);
        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(2, await db.GroupPayRules.IgnoreQueryFilters().CountAsync(r => r.GroupId == data.GroupA));
        }

        // Nothing left to cancel; unknown groups are not found.
        using (var again = await CancelAsync(data.GroupA, Month(next)))
        {
            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        }

        using (var missing = await CancelAsync(999_999, Month(next)))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=payroll"));
        Assert.Equal(AuditActions.PayRuleChangeCancelled, trail.Items[0].Action);
        Assert.Contains("\"from\":\"" + Month(next), trail.Items[0].Details, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2026-09-15", "out_of_range")]
    [InlineData("2019-12-01", "out_of_range")]
    [InlineData("+2", "out_of_range")]
    [InlineData("2026-09-01", "month_closed")]
    [InlineData("2026-08-01", "month_closed")]
    public async Task A_rule_cannot_start_in_a_closed_month_or_out_of_range(string from, string code)
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 1, percentBasisPoints = 7000 }, "2026-01-01"));
        using (var close = await manager.PostAsync("/api/books/2026-09/close", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        }

        var thisMonth = new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
        if (from == "+2")
        {
            from = thisMonth.AddMonths(2).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        }

        Assert.Equal([code], await ErrorsAsync(await SetRuleAsync(manager, data.GroupA, new { kind = 1, percentBasisPoints = 1000 }, from), "from"));
        Assert.Equal(7000, (await RuleAtAsync(manager, data.GroupA, "2026-09")).Rule!.PercentBasisPoints);

        // The month after the closed one, and next month, are open.
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 1, percentBasisPoints = 1000 }, "2026-10-01"));
        var next = thisMonth.AddMonths(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 1, percentBasisPoints = 2000 }, next));
        Assert.Equal(7000, (await StatementAsync(manager)).Teachers.Single(t => t.TeacherId == data.Teacher1).DuePiasters);
    }

    [Theory]
    [InlineData(1, null, null, "percentBasisPoints", "required")]
    [InlineData(1, 10001, null, "percentBasisPoints", "out_of_range")]
    [InlineData(1, -1, null, "percentBasisPoints", "out_of_range")]
    [InlineData(2, null, null, "amountPiasters", "required")]
    [InlineData(3, null, -5, "amountPiasters", "out_of_range")]
    [InlineData(2, null, 100_000_001, "amountPiasters", "out_of_range")]
    [InlineData(9, null, 100, "kind", "out_of_range")]
    public async Task Invalid_rules_are_refused(int kind, int? percent, int? amount, string field, string code)
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);

        Assert.Equal([code], await ErrorsAsync(
            await SetRuleAsync(manager, data.GroupA, new { kind, percentBasisPoints = percent, amountPiasters = amount }), field));
        var rules = await ReadAsync<List<GroupPayRuleItem>>(await manager.GetAsync("/api/payroll/rules"));
        Assert.Null(rules.Single(r => r.GroupId == data.GroupA).Rule);
    }

    [Fact]
    public async Task The_statement_applies_each_rule_to_the_month_and_lists_groups_without_one()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 1, percentBasisPoints = 7000 }));
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupB, new { kind = 2, amountPiasters = 15000 }));
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupD, new { kind = 3, amountPiasters = 50000 }));

        var statement = await StatementAsync(manager);
        Assert.Equal(new DateOnly(2026, 9, 1), statement.Month);
        Assert.Equal(["Pay Teacher", "Teacher Two"], statement.Teachers.Select(t => t.TeacherName));

        var one = statement.Teachers[0];
        var line = Assert.Single(one.Lines);
        Assert.Equal(data.GroupA, line.GroupId);
        Assert.Equal(1, line.Charges);
        Assert.Equal(CentreData.PaidPiasters, line.CollectedPiasters);
        Assert.Equal(1, line.Sessions);
        Assert.Equal(7000, line.DuePiasters); // 70% of 100 EGP collected
        Assert.Equal(new { Due = 7000, Paid = 0, Remaining = 7000 }, new { Due = one.DuePiasters, Paid = one.PaidPiasters, Remaining = one.RemainingPiasters });

        var two = statement.Teachers[1];
        Assert.Equal(3, Assert.Single(two.Lines).Sessions); // the October session does not count
        Assert.Equal(45000, two.DuePiasters);

        // Group D had nothing in September, so its fixed amount is not due; C has no rule.
        Assert.Equal([data.GroupC], statement.GroupsWithoutRule.Select(g => g.GroupId));
        Assert.Equal(52000, statement.DuePiasters);
        Assert.Equal(52000, statement.RemainingPiasters);

        var august = await StatementAsync(manager, "2026-08");
        var fixedLine = Assert.Single(Assert.Single(august.Teachers).Lines);
        Assert.Equal((data.GroupD, 50000), (fixedLine.GroupId, fixedLine.DuePiasters));

        Assert.Equal(["out_of_range"], await ErrorsAsync(await manager.GetAsync("/api/payroll?month=2026-9"), "month"));
        Assert.Equal(["out_of_range"], await ErrorsAsync(await manager.GetAsync("/api/payroll?month=2019-12"), "month"));
    }

    [Theory]
    [InlineData(PayKind.Percentage, 3333, null, 101, 0, 33)]
    [InlineData(PayKind.Percentage, 10000, null, 25000, 0, 25000)]
    [InlineData(PayKind.Percentage, 0, null, 25000, 0, 0)]
    [InlineData(PayKind.Percentage, 7000, null, 2_000_000_000, 0, 1_400_000_000)]
    [InlineData(PayKind.PerSession, null, 15000, 999, 4, 60000)]
    [InlineData(PayKind.FixedMonthly, null, 50000, 0, 0, 50000)]
    public void Shares_are_rounded_down_without_overflow(PayKind kind, int? percent, int? amount, int collected, int sessions, int due) =>
        Assert.Equal(due, PayrollService.Due(new PayRuleView(kind, percent, amount), collected, sessions));

    [Fact]
    public async Task Payouts_are_stored_as_paid_voided_with_a_reason_and_audited()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(manager, data.GroupA, new { kind = 1, percentBasisPoints = 7000 }));

        var first = await ReadAsync<PayoutView>(await PayAsync(manager, data.Teacher1, 5000, notes: " دفعة أولى "), HttpStatusCode.Created);
        Assert.Equal((1, "Pay Teacher", "Pay Manager", "دفعة أولى"), (first.Number, first.TeacherName, first.RecordedByName, first.Notes));
        var wrong = await ReadAsync<PayoutView>(await PayAsync(manager, data.Teacher1, 9000), HttpStatusCode.Created);
        Assert.Equal(2, wrong.Number);

        var statement = await StatementAsync(manager);
        Assert.Equal((7000, 14000, -7000), (statement.Teachers[0].DuePiasters, statement.Teachers[0].PaidPiasters, statement.Teachers[0].RemainingPiasters));

        Assert.Equal(["required"], await ErrorsAsync(await manager.PostAsync($"/api/payroll/payouts/{wrong.Id}/void", new { reason = "" }), "reason"));
        var voided = await ReadAsync<PayoutView>(await manager.PostAsync($"/api/payroll/payouts/{wrong.Id}/void", new { reason = "مكرر" }));
        Assert.True(voided.IsVoided);
        Assert.Equal("Pay Manager", voided.VoidedByName);
        Assert.Equal(["already_voided"], await ErrorsAsync(
            await manager.PostAsync($"/api/payroll/payouts/{wrong.Id}/void", new { reason = "x" }), "id", HttpStatusCode.Conflict));

        statement = await StatementAsync(manager);
        Assert.Equal((5000, 2000), (statement.Teachers[0].PaidPiasters, statement.Teachers[0].RemainingPiasters));

        var all = await ReadAsync<PagedResult<PayoutView>>(await manager.GetAsync($"/api/payroll/payouts?month={September}"));
        Assert.Equal([wrong.Id, first.Id], all.Items.Select(p => p.Id));
        var counting = await ReadAsync<PagedResult<PayoutView>>(await manager.GetAsync($"/api/payroll/payouts?month={September}&includeVoided=false"));
        Assert.Equal([first.Id], counting.Items.Select(p => p.Id));
        Assert.Empty((await ReadAsync<PagedResult<PayoutView>>(await manager.GetAsync($"/api/payroll/payouts?teacherId={data.Teacher2}"))).Items);

        var trail = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=payroll"));
        Assert.Equal(
            [(AuditActions.PayoutVoided, "2"), (AuditActions.PayoutCreated, "2"), (AuditActions.PayoutCreated, "1"), (AuditActions.PayRuleSet, data.GroupA.ToString(System.Globalization.CultureInfo.InvariantCulture))],
            trail.Items.Select(i => (i.Action, i.EntityRef)));
        using var details = JsonDocument.Parse(trail.Items[0].Details!);
        Assert.Equal("مكرر", details.RootElement.GetProperty("reason").GetString());
        Assert.Equal(9000, details.RootElement.GetProperty("amountPiasters").GetInt32());
    }

    [Fact]
    public async Task A_teacher_with_payouts_but_nothing_due_still_appears()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);

        await ReadAsync<PayoutView>(await PayAsync(manager, data.Teacher2, 1000), HttpStatusCode.Created);
        var statement = await StatementAsync(manager);
        var teacher = Assert.Single(statement.Teachers);
        Assert.Equal((data.Teacher2, 0, 1000, -1000), (teacher.TeacherId, teacher.DuePiasters, teacher.PaidPiasters, teacher.RemainingPiasters));
        Assert.Empty(teacher.Lines);
    }

    [Theory]
    [InlineData("teacherId", 0, "2026-09-01", 100, "2026-09-28", "not_found")]
    [InlineData("month", -1, "2026-09-15", 100, "2026-09-28", "out_of_range")]
    [InlineData("month", -1, "2019-12-01", 100, "2026-09-28", "out_of_range")]
    [InlineData("month", -1, "2099-01-01", 100, "2026-09-28", "out_of_range")]
    [InlineData("amountPiasters", -1, "2026-09-01", 0, "2026-09-28", "out_of_range")]
    [InlineData("amountPiasters", -1, "2026-09-01", 100_000_001, "2026-09-28", "out_of_range")]
    [InlineData("paidOn", -1, "2026-09-01", 100, "2099-01-01", "in_future")]
    [InlineData("paidOn", -1, "2026-09-01", 100, "2019-01-01", "out_of_range")]
    public async Task Invalid_payouts_are_refused(string field, int teacherId, string month, int amount, string paidOn, string code)
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);

        Assert.Equal([code], await ErrorsAsync(await PayAsync(manager, teacherId == -1 ? data.Teacher1 : teacherId, amount, month, paidOn), field));
        Assert.Equal(["too_long"], await ErrorsAsync(await PayAsync(manager, data.Teacher1, 100, notes: new string('x', 501)), "notes"));
        Assert.Equal(0, (await ReadAsync<PagedResult<PayoutView>>(await manager.GetAsync("/api/payroll/payouts"))).Total);
    }

    [Fact]
    public async Task Payouts_come_off_the_profit_of_the_month_they_were_paid_in()
    {
        var centre = await CentreAsync();
        using var manager = centre.Manager;
        var data = await SeedAsync(centre);
        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/expenses", new { enabled = true }));

        await ReadAsync<PayoutView>(await PayAsync(manager, data.Teacher1, 3000, paidOn: "2026-09-30"), HttpStatusCode.Created);
        // September's pay handed over in October counts in October.
        await ReadAsync<PayoutView>(await PayAsync(manager, data.Teacher2, 4000, paidOn: "2026-10-01"), HttpStatusCode.Created);
        var voided = await ReadAsync<PayoutView>(await PayAsync(manager, data.Teacher1, 50000, paidOn: "2026-09-10"), HttpStatusCode.Created);
        await ReadAsync<PayoutView>(await manager.PostAsync($"/api/payroll/payouts/{voided.Id}/void", new { reason = "x" }));

        var september = await ReadAsync<ProfitReport>(await manager.GetAsync("/api/reports/profit?month=2026-09"));
        Assert.Equal((CentreData.PaidPiasters, 0, 3000, CentreData.PaidPiasters - 3000),
            (september.CashReceivedPiasters, september.ExpensesPiasters, september.TeacherPayoutsPiasters, september.NetPiasters));
        var october = await ReadAsync<ProfitReport>(await manager.GetAsync("/api/reports/profit?month=2026-10"));
        Assert.Equal((4000, -4000), (october.TeacherPayoutsPiasters, october.NetPiasters));
    }

    [Fact]
    public async Task Payroll_needs_the_feature_and_the_full_plan()
    {
        var off = await CentreAsync(payroll: false);
        using (var manager = off.Manager)
        {
            foreach (var response in new[]
            {
                await manager.GetAsync("/api/payroll/rules"),
                await manager.GetAsync($"/api/payroll?month={September}"),
                await manager.GetAsync("/api/payroll/payouts"),
                await manager.PostAsync("/api/payroll/payouts", new { teacherId = 1, month = "2026-09-01", amountPiasters = 1 }),
                await SetRuleAsync(manager, 1, new { kind = 3, amountPiasters = 1 }),
            })
            {
                Assert.Equal("feature_disabled", await ProblemCodeAsync(response));
            }
        }

        var basic = await CentreAsync(Plan.BasicId, payroll: false);
        using (var manager = basic.Manager)
        {
            Assert.Equal(["not_in_plan"], await ErrorsAsync(
                await manager.SendAsync(HttpMethod.Put, "/api/features/teacher_payroll", new { enabled = true }), "key", HttpStatusCode.Conflict));
        }
    }

    [Fact]
    public async Task Employees_cannot_use_payroll_even_with_the_feature_on()
    {
        using var manager = new BrowserSession(fixture.Factory, "alnoor.test");
        using (var login = await manager.LoginAsync("manager@alnoor.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/teacher_payroll", new { enabled = true }));
        try
        {
            using var employee = new BrowserSession(fixture.Factory, "alnoor.test");
            using (var login = await employee.LoginAsync("01000000002", TestUsers.Password))
            {
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            }

            foreach (var response in new[]
            {
                await employee.GetAsync("/api/payroll/rules"),
                await employee.GetAsync($"/api/payroll?month={September}"),
                await employee.PostAsync("/api/payroll/payouts", new { teacherId = fixture.Alnoor.TeacherId, month = "2026-09-01", amountPiasters = 1 }),
            })
            {
                Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
                Assert.NotEqual("feature_disabled", await ProblemCodeAsync(response));
            }

            using var allowed = await manager.GetAsync("/api/payroll/rules");
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }
        finally
        {
            await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, "/api/features/teacher_payroll", new { enabled = false }));
        }
    }

    [Fact]
    public async Task A_centre_never_touches_another_centres_rules_teachers_or_payouts()
    {
        var first = await CentreAsync();
        var second = await CentreAsync();
        using var a = first.Manager;
        using var b = second.Manager;
        var data = await SeedAsync(first);
        await ReadAsync<GroupPayRuleItem>(await SetRuleAsync(a, data.GroupA, new { kind = 1, percentBasisPoints = 5000 }));
        var payout = await ReadAsync<PayoutView>(await PayAsync(a, data.Teacher1, 2500), HttpStatusCode.Created);

        Assert.Empty(await ReadAsync<List<GroupPayRuleItem>>(await b.GetAsync("/api/payroll/rules")));
        using (var rule = await SetRuleAsync(b, data.GroupA, new { kind = 3, amountPiasters = 1 }))
        {
            Assert.Equal(HttpStatusCode.NotFound, rule.StatusCode);
        }

        Assert.Equal(["not_found"], await ErrorsAsync(await PayAsync(b, data.Teacher1, 100), "teacherId"));
        Assert.Empty((await StatementAsync(b)).Teachers);
        Assert.Empty((await ReadAsync<PagedResult<PayoutView>>(await b.GetAsync("/api/payroll/payouts"))).Items);
        foreach (var response in new[]
        {
            await b.GetAsync($"/api/payroll/payouts/{payout.Id}"),
            await b.PostAsync($"/api/payroll/payouts/{payout.Id}/void", new { reason = "x" }),
        })
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
        }

        Assert.False((await ReadAsync<PayoutView>(await a.GetAsync($"/api/payroll/payouts/{payout.Id}"))).IsVoided);
        Assert.Equal(new PayRuleView(PayKind.Percentage, 5000, null),
            (await ReadAsync<List<GroupPayRuleItem>>(await a.GetAsync("/api/payroll/rules"))).Single(r => r.GroupId == data.GroupA).Rule);
    }
}
