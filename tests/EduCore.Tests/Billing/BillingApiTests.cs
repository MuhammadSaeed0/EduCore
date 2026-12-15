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
/// Monthly charges, payments, voids, discounts and reports through the API. Each test works on its
/// own groups and students in its own past month (enrollments end inside that month), so tests
/// sharing the database do not disturb each other's figures.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class BillingApiTests(ApiFixture fixture)
{
    private CentreData Own => fixture.Alnoor;

    private static DateOnly Today => new CentreClock(TimeProvider.System).Today;

    private static DateOnly CurrentMonth => Months.Start(Today);

    private async Task<BrowserSession> SignInAsync(string login)
    {
        var browser = new BrowserSession(fixture.Factory, "alnoor.test");
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private Task<BrowserSession> ManagerAsync() => SignInAsync("manager@alnoor.test");

    private Task<BrowserSession> EmployeeAsync() => SignInAsync("01000000002");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected)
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
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private static async Task<int> TeacherAsync(BrowserSession browser) =>
        (await ReadAsync<TeacherView>(await browser.PostAsync("/api/teachers", new { fullName = Unique("Billing Teacher") }), HttpStatusCode.Created)).Id;

    private async Task<GroupView> GroupAsync(BrowserSession browser, int feePiasters, int? teacherId = null) =>
        await ReadAsync<GroupView>(await browser.PostAsync("/api/groups", new
        {
            name = Unique("Billing Group"),
            subjectId = Own.SubjectId,
            gradeId = Own.GradeId,
            teacherId = teacherId ?? await TeacherAsync(browser),
            monthlyFeePiasters = feePiasters,
        }), HttpStatusCode.Created);

    private async Task<int> StudentAsync(BrowserSession browser, string? guardianPhone = null) =>
        (await ReadAsync<StudentView>(
            await browser.PostAsync("/api/students", new { fullName = Unique("Billing Student"), gradeId = Own.GradeId, guardianPhone }),
            HttpStatusCode.Created)).Id;

    private static async Task<int> EnrollAsync(BrowserSession browser, int groupId, int studentId, string enrolledOn, string? leftOn = null)
    {
        var enrollment = await ReadAsync<EnrollmentView>(
            await browser.PostAsync($"/api/groups/{groupId}/enrollments", new { studentId, enrolledOn }), HttpStatusCode.Created);
        if (leftOn is not null)
        {
            await ReadAsync<EnrollmentView>(
                await browser.PostAsync($"/api/groups/{groupId}/enrollments/{enrollment.Id}/end", new { leftOn }), HttpStatusCode.OK);
        }

        return enrollment.Id;
    }

    private static async Task<GenerateResult> GenerateAsync(BrowserSession browser, string month) =>
        await ReadAsync<GenerateResult>(await browser.PostAsync($"/api/charges/generate?month={month}"), HttpStatusCode.OK);

    private static async Task<List<ChargeView>> ChargesAsync(BrowserSession browser, string query) =>
        [.. (await ReadAsync<PagedResult<ChargeView>>(await browser.GetAsync($"/api/charges?pageSize=200&{query}"), HttpStatusCode.OK)).Items];

    private static Task<HttpResponseMessage> PayAsync(BrowserSession browser, int studentId, params (int ChargeId, int Amount)[] allocations) =>
        PayOnAsync(browser, studentId, null, allocations);

    private static Task<HttpResponseMessage> PayOnAsync(BrowserSession browser, int studentId, string? paidOn, params (int ChargeId, int Amount)[] allocations) =>
        browser.PostAsync("/api/payments", new
        {
            studentId,
            paidOn,
            allocations = allocations.Select(a => new { chargeId = a.ChargeId, amountPiasters = a.Amount }).ToArray(),
        });

    // ---- Generating months ----------------------------------------------------------------------

    [Fact]
    public async Task Generating_charges_every_member_of_the_month_once_at_the_fee_of_the_day()
    {
        using var browser = await ManagerAsync();
        var group = await GroupAsync(browser, 30000);
        var free = await GroupAsync(browser, 0);

        var before = await StudentAsync(browser);        // joined before the month, still there
        var lastDay = await StudentAsync(browser);       // joined on the month's last day
        var leftFirstDay = await StudentAsync(browser);  // left on the month's first day
        var leftBefore = await StudentAsync(browser);    // left the day before the month
        var after = await StudentAsync(browser);         // joined after the month
        var freeOnly = await StudentAsync(browser);      // only in a group with no fee
        await EnrollAsync(browser, group.Id, before, "2021-02-10");
        await EnrollAsync(browser, group.Id, lastDay, "2021-03-31");
        await EnrollAsync(browser, group.Id, leftFirstDay, "2021-01-01", "2021-03-01");
        await EnrollAsync(browser, group.Id, leftBefore, "2021-01-05", "2021-02-28");
        await EnrollAsync(browser, group.Id, after, "2021-04-01");
        await EnrollAsync(browser, free.Id, freeOnly, "2021-03-01");

        var first = await GenerateAsync(browser, "2021-03");
        Assert.Equal((new DateOnly(2021, 3, 1), 3, 0), (first.Month, first.Created, first.AlreadyExisting));

        var march = await ChargesAsync(browser, $"month=2021-03&groupId={group.Id}");
        Assert.Equal(new[] { before, lastDay, leftFirstDay }.Order(), march.Select(c => c.StudentId).Order());
        Assert.All(march, c => Assert.Equal((30000, 0, 30000, 30000), (c.AmountPiasters, c.PaidPiasters, c.NetPiasters, c.RemainingPiasters)));
        Assert.Empty(await ChargesAsync(browser, $"month=2021-03&groupId={free.Id}"));

        // Running it again adds nothing.
        var again = await GenerateAsync(browser, "2021-03");
        Assert.Equal((0, 3), (again.Created, again.AlreadyExisting));

        // A new fee applies to months generated afterwards only.
        await ReadAsync<GroupView>(await browser.SendAsync(HttpMethod.Put, $"/api/groups/{group.Id}", new
        {
            name = group.Name, subjectId = group.SubjectId, gradeId = group.GradeId, teacherId = group.TeacherId, monthlyFeePiasters = 40000,
        }), HttpStatusCode.OK);
        await GenerateAsync(browser, "2021-04");
        Assert.All(await ChargesAsync(browser, $"month=2021-04&groupId={group.Id}"), c => Assert.Equal(40000, c.AmountPiasters));
        Assert.All(await ChargesAsync(browser, $"month=2021-03&groupId={group.Id}"), c => Assert.Equal(30000, c.AmountPiasters));
    }

    [Fact]
    public async Task Generating_accepts_months_up_to_next_month_only()
    {
        using var browser = await ManagerAsync();
        var tooFar = CurrentMonth.AddMonths(2).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

        foreach (var month in new[] { tooFar, "2019-12", "2021-13", "abc", "" })
        {
            Assert.Contains("out_of_range", await ErrorCodesAsync(await browser.PostAsync($"/api/charges/generate?month={month}"), "month"));
        }

        var next = CurrentMonth.AddMonths(1).ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);
        await GenerateAsync(browser, next);
    }

    // ---- Payments -------------------------------------------------------------------------------

    [Fact]
    public async Task Payments_are_split_over_the_students_charges_with_the_recorder_taken_from_the_session()
    {
        using var manager = await ManagerAsync();
        var groupA = await GroupAsync(manager, 30000);
        var groupB = await GroupAsync(manager, 20000);
        var student = await StudentAsync(manager);
        var someoneElse = await StudentAsync(manager);
        await EnrollAsync(manager, groupA.Id, student, "2021-05-01", "2021-05-31");
        await EnrollAsync(manager, groupB.Id, student, "2021-05-01", "2021-05-31");
        await EnrollAsync(manager, groupA.Id, someoneElse, "2021-05-01", "2021-05-31");
        await GenerateAsync(manager, "2021-05");
        var charges = await ChargesAsync(manager, $"month=2021-05&studentId={student}");
        var chargeA = charges.Single(c => c.GroupId == groupA.Id);
        var chargeB = charges.Single(c => c.GroupId == groupB.Id);
        var otherCharge = (await ChargesAsync(manager, $"month=2021-05&studentId={someoneElse}")).Single();

        using var employee = await EmployeeAsync();
        var previous = (await ReadAsync<PagedResult<PaymentListItem>>(await employee.GetAsync("/api/payments?pageSize=1"), HttpStatusCode.OK)).Items[0];

        // The body tries to name another recorder: it is ignored.
        var payment = await ReadAsync<PaymentView>(await employee.PostAsync("/api/payments", new
        {
            studentId = student,
            notes = "cash",
            recordedByUserId = fixture.Users.AlnoorManager.Id,
            recordedByName = "Someone Else",
            allocations = new[] { new { chargeId = chargeA.Id, amountPiasters = 30000 }, new { chargeId = chargeB.Id, amountPiasters = 5000 } },
        }), HttpStatusCode.Created);

        Assert.Equal(35000, payment.AmountPiasters);
        Assert.Equal(Today, payment.PaidOn);
        Assert.Equal("Alnoor Employee", payment.RecordedByName);
        Assert.True(payment.ReceiptNumber > previous.ReceiptNumber);
        Assert.Equal(2, payment.Allocations.Count);

        var balance = await ReadAsync<StudentBalance>(await employee.GetAsync($"/api/students/{student}/balance"), HttpStatusCode.OK);
        Assert.Equal((50000, 35000, 15000, 0), (balance.NetPiasters, balance.PaidPiasters, balance.DuePiasters, balance.UpcomingPiasters));
        Assert.Equal(payment.Id, Assert.Single(balance.RecentPayments).Id);

        // What cannot be paid.
        var tomorrow = Today.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains("exceeds_remaining", await ErrorCodesAsync(await PayAsync(employee, student, (chargeB.Id, 15001)), "allocations"));
        Assert.Contains("exceeds_remaining", await ErrorCodesAsync(await PayAsync(employee, student, (chargeA.Id, 1)), "allocations"));
        Assert.Contains("duplicated", await ErrorCodesAsync(await PayAsync(employee, student, (chargeB.Id, 100), (chargeB.Id, 100)), "allocations"));
        Assert.Contains("out_of_range", await ErrorCodesAsync(await PayAsync(employee, student, (chargeB.Id, 0)), "allocations"));
        Assert.Contains("required", await ErrorCodesAsync(await PayAsync(employee, student), "allocations"));
        Assert.Contains("wrong_student", await ErrorCodesAsync(await PayAsync(employee, student, (otherCharge.Id, 100)), "allocations"));
        Assert.Contains("in_future", await ErrorCodesAsync(await PayOnAsync(employee, student, tomorrow, (chargeB.Id, 100)), "paidOn"));

        // The rest of charge B can be paid.
        await ReadAsync<PaymentView>(await PayAsync(employee, student, (chargeB.Id, 15000)), HttpStatusCode.Created);
        Assert.All(await ChargesAsync(employee, $"studentId={student}"), c => Assert.Equal(0, c.RemainingPiasters));
    }

    [Fact]
    public async Task Voiding_keeps_the_payment_and_makes_its_charges_unpaid_again()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager, 30000);
        var student = await StudentAsync(manager);
        await EnrollAsync(manager, group.Id, student, "2021-06-01", "2021-06-30");
        await GenerateAsync(manager, "2021-06");
        var charge = (await ChargesAsync(manager, $"month=2021-06&studentId={student}")).Single();
        var payment = await ReadAsync<PaymentView>(await PayAsync(manager, student, (charge.Id, 30000)), HttpStatusCode.Created);

        using var employee = await EmployeeAsync();
        using (var forbidden = await employee.PostAsync($"/api/payments/{payment.Id}/void", new { reason = "mistake" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        Assert.Contains("required", await ErrorCodesAsync(await manager.PostAsync($"/api/payments/{payment.Id}/void", new { reason = "  " }), "reason"));

        var voided = await ReadAsync<PaymentView>(await manager.PostAsync($"/api/payments/{payment.Id}/void", new { reason = "Wrong student" }), HttpStatusCode.OK);
        Assert.True(voided.IsVoided);
        Assert.Equal(("Alnoor Manager", "Wrong student"), (voided.VoidedByName, voided.VoidReason));
        Assert.Equal(30000, (await ChargesAsync(manager, $"studentId={student}")).Single().RemainingPiasters);

        Assert.Contains("already_voided", await ErrorCodesAsync(await manager.PostAsync($"/api/payments/{payment.Id}/void", new { reason = "again" }), "id"));

        var all = await ReadAsync<PagedResult<PaymentListItem>>(await manager.GetAsync($"/api/payments?studentId={student}"), HttpStatusCode.OK);
        Assert.True(Assert.Single(all.Items).IsVoided);
        var valid = await ReadAsync<PagedResult<PaymentListItem>>(await manager.GetAsync($"/api/payments?studentId={student}&includeVoided=false"), HttpStatusCode.OK);
        Assert.Empty(valid.Items);

        // The charge can be paid again.
        await ReadAsync<PaymentView>(await PayAsync(manager, student, (charge.Id, 30000)), HttpStatusCode.Created);
    }

    [Fact]
    public async Task Discounts_are_for_managers_and_cannot_go_below_what_is_paid()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager, 30000);
        var student = await StudentAsync(manager);
        await EnrollAsync(manager, group.Id, student, "2021-08-01", "2021-08-31");
        await GenerateAsync(manager, "2021-08");
        var charge = (await ChargesAsync(manager, $"month=2021-08&studentId={student}")).Single();

        using var employee = await EmployeeAsync();
        using (var forbidden = await employee.SendAsync(HttpMethod.Put, $"/api/charges/{charge.Id}/discount", new { discountPiasters = 100 }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        var discounted = await ReadAsync<ChargeView>(
            await manager.SendAsync(HttpMethod.Put, $"/api/charges/{charge.Id}/discount", new { discountPiasters = 5000, reason = "Sibling" }), HttpStatusCode.OK);
        Assert.Equal((5000, 25000, "Sibling"), (discounted.DiscountPiasters, discounted.NetPiasters, discounted.DiscountReason));

        Assert.Contains("out_of_range", await ErrorCodesAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/charges/{charge.Id}/discount", new { discountPiasters = 30001 }), "discountPiasters"));
        Assert.Contains("out_of_range", await ErrorCodesAsync(
            await manager.SendAsync(HttpMethod.Put, $"/api/charges/{charge.Id}/discount", new { discountPiasters = -1 }), "discountPiasters"));

        await ReadAsync<PaymentView>(await PayAsync(manager, student, (charge.Id, 20000)), HttpStatusCode.Created);
        using (var belowPaid = await manager.SendAsync(HttpMethod.Put, $"/api/charges/{charge.Id}/discount", new { discountPiasters = 10001 }))
        {
            Assert.Equal(HttpStatusCode.Conflict, belowPaid.StatusCode);
        }

        var fullyPaid = await ReadAsync<ChargeView>(
            await manager.SendAsync(HttpMethod.Put, $"/api/charges/{charge.Id}/discount", new { discountPiasters = 10000, reason = "Agreed" }), HttpStatusCode.OK);
        Assert.Equal(0, fullyPaid.RemainingPiasters);

        // Removing the discount clears its reason.
        var cleared = await ReadAsync<ChargeView>(
            await manager.SendAsync(HttpMethod.Put, $"/api/charges/{charge.Id}/discount", new { discountPiasters = 0, reason = "ignored" }), HttpStatusCode.OK);
        Assert.Null(cleared.DiscountReason);
    }

    // ---- Concurrency ------------------------------------------------------------------------------

    [Fact]
    public async Task Simultaneous_payments_get_different_receipt_numbers()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager, 30000);
        var students = new List<int>();
        for (var i = 0; i < 8; i++)
        {
            var student = await StudentAsync(manager);
            await EnrollAsync(manager, group.Id, student, "2021-11-01", "2021-11-30");
            students.Add(student);
        }

        await GenerateAsync(manager, "2021-11");
        var charges = await ChargesAsync(manager, $"month=2021-11&groupId={group.Id}");

        var sessions = new List<BrowserSession>();
        for (var i = 0; i < students.Count; i++)
        {
            sessions.Add(await ManagerAsync());
        }

        var responses = await Task.WhenAll(students.Select((student, i) =>
            PayAsync(sessions[i], student, (charges.Single(c => c.StudentId == student).Id, 1000))));
        var payments = await Task.WhenAll(responses.Select(r => ReadAsync<PaymentView>(r, HttpStatusCode.Created)));
        sessions.ForEach(s => s.Dispose());

        Assert.Equal(payments.Length, payments.Select(p => p.ReceiptNumber).Distinct().Count());
    }

    [Fact]
    public async Task Simultaneous_payments_cannot_overpay_a_charge()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager, 30000);
        var student = await StudentAsync(manager);
        await EnrollAsync(manager, group.Id, student, "2021-12-01", "2021-12-31");
        await GenerateAsync(manager, "2021-12");
        var charge = (await ChargesAsync(manager, $"month=2021-12&studentId={student}")).Single();

        using var first = await ManagerAsync();
        using var second = await EmployeeAsync();
        var responses = await Task.WhenAll(PayAsync(first, student, (charge.Id, 30000)), PayAsync(second, student, (charge.Id, 30000)));
        var statuses = responses.Select(r => r.StatusCode).ToList();
        foreach (var response in responses)
        {
            response.Dispose();
        }

        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.Created));
        Assert.Contains(statuses, s => s is HttpStatusCode.BadRequest or HttpStatusCode.Conflict);
        var after = (await ChargesAsync(manager, $"studentId={student}")).Single();
        Assert.Equal((30000, 0), (after.PaidPiasters, after.RemainingPiasters));
    }

    // ---- Reports ----------------------------------------------------------------------------------

    [Fact]
    public async Task Monthly_report_adds_up_the_months_charges_and_the_cash_received()
    {
        using var manager = await ManagerAsync();
        var teacherA = await TeacherAsync(manager);
        var teacherB = await TeacherAsync(manager);
        var groupA = await GroupAsync(manager, 30000, teacherA);
        var groupB = await GroupAsync(manager, 20000, teacherB);
        var a1 = await StudentAsync(manager);
        var a2 = await StudentAsync(manager);
        var b1 = await StudentAsync(manager);
        await EnrollAsync(manager, groupA.Id, a1, "2020-07-01", "2020-07-31");
        await EnrollAsync(manager, groupA.Id, a2, "2020-07-01", "2020-07-31");
        await EnrollAsync(manager, groupB.Id, b1, "2020-07-01", "2020-07-20");
        await GenerateAsync(manager, "2020-07");
        var july = await ChargesAsync(manager, "month=2020-07");
        int ChargeOf(int student) => july.Single(c => c.StudentId == student).Id;

        await ReadAsync<ChargeView>(
            await manager.SendAsync(HttpMethod.Put, $"/api/charges/{ChargeOf(a2)}/discount", new { discountPiasters = 5000 }), HttpStatusCode.OK);
        await ReadAsync<PaymentView>(await PayOnAsync(manager, a1, "2020-07-10", (ChargeOf(a1), 30000)), HttpStatusCode.Created);
        await ReadAsync<PaymentView>(await PayOnAsync(manager, b1, "2020-08-02", (ChargeOf(b1), 10000)), HttpStatusCode.Created);
        var voided = await ReadAsync<PaymentView>(await PayOnAsync(manager, a2, "2020-07-15", (ChargeOf(a2), 7000)), HttpStatusCode.Created);
        await ReadAsync<PaymentView>(await manager.PostAsync($"/api/payments/{voided.Id}/void", new { reason = "test" }), HttpStatusCode.OK);

        var report = await ReadAsync<MonthlyReport>(await manager.GetAsync("/api/reports/monthly?month=2020-07"), HttpStatusCode.OK);
        Assert.Equal((3, 80000, 5000, 75000), (report.Charges, report.AmountPiasters, report.DiscountPiasters, report.NetPiasters));
        Assert.Equal((40000, 35000), (report.CollectedPiasters, report.RemainingPiasters));
        Assert.Equal((30000, 1, 1), (report.CashReceivedPiasters, report.Payments, report.VoidedPayments));

        var lineA = report.Groups.Single(g => g.GroupId == groupA.Id);
        Assert.Equal((2, 55000, 30000, 25000), (lineA.Charges, lineA.NetPiasters, lineA.CollectedPiasters, lineA.RemainingPiasters));
        var lineB = report.Groups.Single(g => g.GroupId == groupB.Id);
        Assert.Equal((1, 20000, 10000, 10000), (lineB.Charges, lineB.NetPiasters, lineB.CollectedPiasters, lineB.RemainingPiasters));
        Assert.Equal(55000, report.Teachers.Single(t => t.TeacherId == teacherA).NetPiasters);
        Assert.Equal(10000, report.Teachers.Single(t => t.TeacherId == teacherB).CollectedPiasters);

        // August: cash received for July's charge, but no August charges.
        var august = await ReadAsync<MonthlyReport>(await manager.GetAsync("/api/reports/monthly?month=2020-08"), HttpStatusCode.OK);
        Assert.Equal((0, 10000, 1), (august.Charges, august.CashReceivedPiasters, august.Payments));

        Assert.Contains("out_of_range", await ErrorCodesAsync(await manager.GetAsync("/api/reports/monthly?month=bad"), "month"));
    }

    [Fact]
    public async Task Overdue_lists_unpaid_charges_up_to_the_current_month_only()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager, 30000);
        var owing = await StudentAsync(manager);
        var settled = await StudentAsync(manager);
        await EnrollAsync(manager, group.Id, owing, "2020-09-01", "2020-10-31");
        await EnrollAsync(manager, group.Id, settled, "2020-09-01", "2020-09-30");
        await GenerateAsync(manager, "2020-09");
        await GenerateAsync(manager, "2020-10");
        var settledCharge = (await ChargesAsync(manager, $"studentId={settled}")).Single();
        await ReadAsync<PaymentView>(await PayAsync(manager, settled, (settledCharge.Id, 30000)), HttpStatusCode.Created);

        // Only charged for next month (generated early): nothing is due yet.
        var early = await StudentAsync(manager);
        var nextMonth = CurrentMonth.AddMonths(1);
        await EnrollAsync(manager, group.Id, early, nextMonth.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        await GenerateAsync(manager, nextMonth.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture));
        Assert.Single(await ChargesAsync(manager, $"studentId={early}"));

        using var employee = await EmployeeAsync();
        var overdue = await ReadAsync<PagedResult<OverdueItem>>(await employee.GetAsync("/api/reports/overdue?pageSize=200"), HttpStatusCode.OK);
        var line = overdue.Items.Single(o => o.StudentId == owing);
        Assert.Equal((2, new DateOnly(2020, 9, 1), 60000), (line.Months, line.OldestMonth, line.RemainingPiasters));
        Assert.DoesNotContain(overdue.Items, o => o.StudentId == settled);
        Assert.DoesNotContain(overdue.Items, o => o.StudentId == early);

        var balance = await ReadAsync<StudentBalance>(await employee.GetAsync($"/api/students/{early}/balance"), HttpStatusCode.OK);
        Assert.Equal((0, 30000), (balance.DuePiasters, balance.UpcomingPiasters));
    }

    [Fact]
    public async Task A_family_statement_lists_what_each_child_owes_oldest_first()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager, 20000);
        var other = await GroupAsync(manager, 15000);
        var digits = Random.Shared.Next(1_000_000, 9_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var phone = "0129" + digits;
        var student = await StudentAsync(manager, phone);
        var sibling = await StudentAsync(manager, "+20 129 " + digits);
        var paidUp = await StudentAsync(manager, phone);
        await EnrollAsync(manager, group.Id, student, "2022-05-01", "2022-06-30");
        await EnrollAsync(manager, other.Id, student, "2022-06-01", "2022-06-30");
        await EnrollAsync(manager, group.Id, sibling, "2022-05-01", "2022-05-31");
        await EnrollAsync(manager, group.Id, paidUp, "2022-05-01", "2022-05-31");
        await GenerateAsync(manager, "2022-05");
        await GenerateAsync(manager, "2022-06");

        var mayCharge = (await ChargesAsync(manager, $"studentId={student}&month=2022-05")).Single();
        await ReadAsync<PaymentView>(await PayAsync(manager, student, (mayCharge.Id, 5000)), HttpStatusCode.Created);
        var siblingCharge = (await ChargesAsync(manager, $"studentId={sibling}")).Single();
        await ReadAsync<ChargeView>(
            await manager.SendAsync(HttpMethod.Put, $"/api/charges/{siblingCharge.Id}/discount", new { discountPiasters = 4000, reason = "Sibling" }),
            HttpStatusCode.OK);
        var paidCharge = (await ChargesAsync(manager, $"studentId={paidUp}")).Single();
        await ReadAsync<PaymentView>(await PayAsync(manager, paidUp, (paidCharge.Id, 20000)), HttpStatusCode.Created);

        // A charge generated early for next month is not due yet.
        var later = await GroupAsync(manager, 7000);
        var nextMonth = CurrentMonth.AddMonths(1);
        await EnrollAsync(manager, later.Id, sibling, nextMonth.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        await GenerateAsync(manager, nextMonth.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture));

        using var employee = await EmployeeAsync();
        var statement = await ReadAsync<FamilyStatement>(await employee.GetAsync($"/api/students/{student}/family-statement"), HttpStatusCode.OK);
        Assert.Equal((Today, CurrentMonth, "01" + "29" + digits), (statement.Date, statement.Month, statement.GuardianPhone));
        // The student first, then the siblings by name (paid up ones too, with nothing listed).
        Assert.Equal(student, statement.Members[0].StudentId);
        Assert.Equal(
            statement.Members.Skip(1).OrderBy(m => m.FullName, StringComparer.Ordinal).Select(m => m.StudentId),
            statement.Members.Skip(1).Select(m => m.StudentId));
        Assert.Equal(
            [
                (new DateOnly(2022, 5, 1), group.Name, 20000, 5000, 15000),
                // Same month: by group name.
                .. new[] { (new DateOnly(2022, 6, 1), group.Name, 20000, 0, 20000), (new DateOnly(2022, 6, 1), other.Name, 15000, 0, 15000) }
                    .OrderBy(l => l.Name, StringComparer.Ordinal),
            ],
            statement.Members[0].Lines.Select(l => (l.Month, l.GroupName, l.NetPiasters, l.PaidPiasters, l.RemainingPiasters)));
        Assert.Equal(
            [(student, 50000, 3), (sibling, 16000, 1), (paidUp, 0, 0)],
            statement.Members.OrderBy(m => m.StudentId == student ? 0 : m.StudentId == sibling ? 1 : 2).Select(m => (m.StudentId, m.DuePiasters, m.Lines.Count)));
        Assert.Equal((66000, false), (statement.DuePiasters, statement.MoreSiblings));

        // Without a guardian phone, the statement is the student's own.
        var alone = await StudentAsync(manager);
        var own = await ReadAsync<FamilyStatement>(await employee.GetAsync($"/api/students/{alone}/family-statement"), HttpStatusCode.OK);
        Assert.Equal([alone], own.Members.Select(m => m.StudentId));
        using (var missing = await employee.GetAsync("/api/students/999999/family-statement"))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }
    }

    [Fact]
    public async Task A_balance_lists_the_siblings_sharing_the_guardian_phone_with_what_they_owe()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager, 20000);
        var digits = Random.Shared.Next(1_000_000, 9_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var phone = "0128" + digits;
        var student = await StudentAsync(manager, phone);
        var archived = await StudentAsync(manager, phone);
        var paidUp = await StudentAsync(manager, "+20 128 " + digits); // the same number, written differently
        var noPhone = await StudentAsync(manager);
        var otherFamily = await StudentAsync(manager, "0127" + digits);
        foreach (var id in new[] { student, paidUp, archived, noPhone, otherFamily })
        {
            await EnrollAsync(manager, group.Id, id, "2022-07-01", "2022-07-31");
        }

        await GenerateAsync(manager, "2022-07");
        var paidCharge = (await ChargesAsync(manager, $"studentId={paidUp}")).Single();
        await ReadAsync<PaymentView>(await PayAsync(manager, paidUp, (paidCharge.Id, 20000)), HttpStatusCode.Created);
        var archivedCharge = (await ChargesAsync(manager, $"studentId={archived}")).Single();
        await ReadAsync<ChargeView>(
            await manager.SendAsync(HttpMethod.Put, $"/api/charges/{archivedCharge.Id}/discount", new { discountPiasters = 5000, reason = "Sibling" }),
            HttpStatusCode.OK);

        // Next month's charge (generated early) is not due yet, for a sibling as for the student.
        var later = await GroupAsync(manager, 7000);
        var nextMonth = CurrentMonth.AddMonths(1);
        await EnrollAsync(manager, later.Id, paidUp, nextMonth.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        await GenerateAsync(manager, nextMonth.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture));
        using (var archive = await manager.PostAsync($"/api/students/{archived}/archive"))
        {
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        }

        // A student of another centre with the same guardian phone is never listed.
        using (var other = new BrowserSession(fixture.Factory, "mostakbal.test"))
        {
            using (var login = await other.LoginAsync("manager@mostakbal.test", TestUsers.Password))
            {
                Assert.Equal(HttpStatusCode.OK, login.StatusCode);
            }

            await ReadAsync<StudentView>(
                await other.PostAsync("/api/students", new { fullName = Unique("Other Centre"), gradeId = fixture.Mostakbal.GradeId, guardianPhone = phone }),
                HttpStatusCode.Created);
        }

        using var employee = await EmployeeAsync();
        var balance = await ReadAsync<StudentBalance>(await employee.GetAsync($"/api/students/{student}/balance"), HttpStatusCode.OK);
        // Active first (the archived sibling was added earlier); the discount is taken off.
        Assert.Equal(
            [(paidUp, true, 0), (archived, false, 15000)],
            balance.Siblings.Select(s => (s.StudentId, s.IsActive, s.DuePiasters)));
        Assert.False(balance.MoreSiblings);
        Assert.Equal((20000, 35000), (balance.DuePiasters, balance.FamilyDuePiasters));

        // From the sibling's side the student appears too; a student without a guardian phone has none.
        var fromSibling = await ReadAsync<StudentBalance>(await employee.GetAsync($"/api/students/{paidUp}/balance"), HttpStatusCode.OK);
        Assert.Equal([student, archived], fromSibling.Siblings.Select(s => s.StudentId));
        Assert.Equal((0, 7000, 35000), (fromSibling.DuePiasters, fromSibling.UpcomingPiasters, fromSibling.FamilyDuePiasters));
        var alone = await ReadAsync<StudentBalance>(await employee.GetAsync($"/api/students/{noPhone}/balance"), HttpStatusCode.OK);
        Assert.Empty(alone.Siblings);
        Assert.Equal(alone.DuePiasters, alone.FamilyDuePiasters);
    }

    [Fact]
    public async Task At_most_ten_siblings_are_listed()
    {
        using var manager = await ManagerAsync();
        var phone = "0126" + Random.Shared.Next(1_000_000, 9_999_999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var students = new List<int>();
        for (var i = 0; i < PaymentService.MaxSiblings + 2; i++)
        {
            students.Add(await StudentAsync(manager, phone));
        }

        var balance = await ReadAsync<StudentBalance>(await manager.GetAsync($"/api/students/{students[0]}/balance"), HttpStatusCode.OK);
        Assert.Equal(PaymentService.MaxSiblings, balance.Siblings.Count);
        Assert.True(balance.MoreSiblings);
        Assert.DoesNotContain(students[0], balance.Siblings.Select(s => s.StudentId));
        var statement = await ReadAsync<FamilyStatement>(await manager.GetAsync($"/api/students/{students[0]}/family-statement"), HttpStatusCode.OK);
        Assert.Equal([students[0], .. balance.Siblings.Select(s => s.StudentId)], statement.Members.Select(m => m.StudentId));
        Assert.True(statement.MoreSiblings);

        // Exactly ten siblings: all listed, none left out.
        var last = students[^1];
        using (var archive = await manager.PostAsync($"/api/students/{last}/archive"))
        {
            Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        }

        await using (var db = fixture.CreateDbContext(fixture.Centres.Alnoor))
        {
            var row = await db.Students.SingleAsync(s => s.Id == last);
            row.GuardianPhone = null;
            await db.SaveChangesAsync();
        }

        balance = await ReadAsync<StudentBalance>(await manager.GetAsync($"/api/students/{students[0]}/balance"), HttpStatusCode.OK);
        Assert.Equal(PaymentService.MaxSiblings, balance.Siblings.Count);
        Assert.False(balance.MoreSiblings);
        statement = await ReadAsync<FamilyStatement>(await manager.GetAsync($"/api/students/{students[0]}/family-statement"), HttpStatusCode.OK);
        Assert.Equal(PaymentService.MaxSiblings + 1, statement.Members.Count);
        Assert.False(statement.MoreSiblings);
    }

    // ---- Permissions --------------------------------------------------------------------------------

    [Fact]
    public async Task Employees_record_payments_and_read_balances_but_cannot_manage_billing()
    {
        using var employee = await EmployeeAsync();

        foreach (var path in new[] { "/api/charges", "/api/payments", "/api/reports/overdue", $"/api/students/{Own.StudentId}/balance", $"/api/charges/{Own.ChargeId}", $"/api/payments/{Own.PaymentId}" })
        {
            using var read = await employee.GetAsync(path);
            Assert.True(read.StatusCode == HttpStatusCode.OK, path);
        }

        foreach (var (method, path, body) in new (HttpMethod, string, object?)[]
                 {
                     (HttpMethod.Post, "/api/charges/generate?month=2021-01", null),
                     (HttpMethod.Put, $"/api/charges/{Own.ChargeId}/discount", new { discountPiasters = 100 }),
                     (HttpMethod.Post, $"/api/payments/{Own.PaymentId}/void", new { reason = "x" }),
                     (HttpMethod.Get, "/api/reports/monthly?month=2026-09", null),
                 })
        {
            using var response = await employee.SendAsync(method, path, body);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{method} {path}: {response.StatusCode}");
        }
    }
}
