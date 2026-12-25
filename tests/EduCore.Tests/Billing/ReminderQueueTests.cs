using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Billing;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Messaging;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Billing;

/// <summary>
/// The month's reminders queue: one row per guardian who owes money up to that month, siblings
/// together, with who was already reminded. Opening WhatsApp from a row is recorded, and can be
/// undone for a minute. The centre is shared by other tests, so every test looks for its own
/// guardian and never counts the whole list.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ReminderQueueTests(ApiFixture fixture)
{
    private CentreData Own => fixture.Alnoor;

    private static DateOnly CurrentMonth => Months.Start(new CentreClock(TimeProvider.System).Today);

    private async Task<BrowserSession> SignInAsync(string login, string host = "alnoor.test")
    {
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private Task<BrowserSession> ManagerAsync() => SignInAsync("manager@alnoor.test");

    private Task<BrowserSession> EmployeeAsync() => SignInAsync("01000000002");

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

    private static async Task<string[]> ErrorCodesAsync(HttpResponseMessage response, HttpStatusCode expected, string field)
    {
        using (response)
        {
            Assert.Equal(expected, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpResponseMessage response)
    {
        using (response)
        {
            return response.StatusCode;
        }
    }

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private static string Mobile(string prefix) => prefix + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);

    private static string WhatsApp(string mobile) => "20" + mobile[1..];

    private async Task<StudentView> StudentAsync(
        BrowserSession manager, string? guardianPhone, string? phone = null, string name = "Queue Student", string? guardianName = "Queue Guardian") =>
        await ReadAsync<StudentView>(
            await manager.PostAsync("/api/students", new { fullName = Unique(name), gradeId = Own.GradeId, phone, guardianPhone, guardianName }),
            HttpStatusCode.Created);

    private async Task<int> GroupAsync(BrowserSession manager)
    {
        var teacher = (await ReadAsync<TeacherView>(await manager.PostAsync("/api/teachers", new { fullName = Unique("Queue Teacher") }), HttpStatusCode.Created)).Id;
        return (await ReadAsync<GroupView>(await manager.PostAsync("/api/groups", new
        {
            name = Unique("Queue Group"),
            subjectId = Own.SubjectId,
            gradeId = Own.GradeId,
            teacherId = teacher,
            monthlyFeePiasters = 60000,
        }), HttpStatusCode.Created)).Id;
    }

    /// <summary>Charges written directly, so no other student's month is generated.</summary>
    private async Task ChargeAsync(int studentId, int groupId, DateOnly month, int amount, int discount = 0, int paid = 0)
    {
        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        db.MonthlyCharges.Add(new MonthlyCharge
        {
            StudentId = studentId, GroupId = groupId, Month = month, AmountPiasters = amount, DiscountPiasters = discount, PaidPiasters = paid,
        });
        await db.SaveChangesAsync();
    }

    private static string Path(DateOnly month) => $"/api/reminders?month={Months.Format(month)}";

    private static async Task<IReadOnlyList<ReminderRow>> QueueAsync(BrowserSession browser, DateOnly month)
    {
        var queue = await ReadAsync<ReminderList>(await browser.GetAsync(Path(month)));
        Assert.Equal(month, queue.Month);
        return queue.Rows;
    }

    /// <summary>The one row holding the student, or null when no row does.</summary>
    private static async Task<ReminderRow?> RowAsync(BrowserSession browser, int studentId, DateOnly? month = null) =>
        (await QueueAsync(browser, month ?? CurrentMonth)).SingleOrDefault(r => r.Students.Any(s => s.Id == studentId));

    private static Task<HttpResponseMessage> OpenAsync(BrowserSession browser, int studentId, int? seen = null, DateOnly? month = null) =>
        browser.PostAsync(Path(month ?? CurrentMonth), new { studentId, seenReminderId = seen });

    private static Task<HttpResponseMessage> UndoAsync(BrowserSession browser, int id) =>
        browser.SendAsync(HttpMethod.Delete, $"/api/reminders/{id}", null);

    [Fact]
    public async Task Siblings_share_one_row_with_what_they_owe_up_to_the_chosen_month()
    {
        using var manager = await ManagerAsync();
        using var employee = await EmployeeAsync();
        var group = await GroupAsync(manager);
        var guardian = Mobile("010");
        var first = await StudentAsync(manager, guardian, name: "Queue A");
        var second = await StudentAsync(manager, guardian, name: "Queue B");
        var lastMonth = CurrentMonth.AddMonths(-1);
        await ChargeAsync(first.Id, group, lastMonth, 50000);
        await ChargeAsync(first.Id, group, CurrentMonth, 60000, discount: 5000, paid: 10000);
        await ChargeAsync(first.Id, group, CurrentMonth.AddMonths(1), 60000);
        await ChargeAsync(second.Id, group, CurrentMonth, 30000);

        // Someone who left still owes, as on the overdue page.
        await using (var db = fixture.CreateDbContext(fixture.Centres.Alnoor))
        {
            (await db.Students.SingleAsync(s => s.Id == second.Id)).IsActive = false;
            await db.SaveChangesAsync();
        }

        var row = await RowAsync(employee, first.Id);
        Assert.NotNull(row);
        Assert.Equal(WhatsApp(guardian), row.WhatsAppNumber);
        Assert.Equal(guardian, row.Phone);
        Assert.Equal("Queue Guardian", row.GuardianName);
        Assert.Equal(125000, row.RemainingPiasters);
        Assert.Null(row.Last);
        Assert.Equal(
            [new ReminderStudent(first.Id, first.FullName, true, 95000, false), new ReminderStudent(second.Id, second.FullName, false, 30000, false)],
            row.Students);

        // Last month's queue asks only for what was due by then, so the second sibling is not in it.
        var earlier = await RowAsync(employee, first.Id, lastMonth);
        Assert.NotNull(earlier);
        Assert.Equal(50000, earlier.RemainingPiasters);
        Assert.Equal([first.Id], earlier.Students.Select(s => s.Id));

        var amounts = (await QueueAsync(employee, CurrentMonth)).Select(r => r.RemainingPiasters).ToList();
        Assert.Equal(amounts.OrderDescending(), amounts);
    }

    [Fact]
    public async Task Opening_WhatsApp_writes_one_message_for_the_family_and_is_recorded()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var guardian = Mobile("011");
        var first = await StudentAsync(manager, guardian, name: "Queue A", guardianName: null);
        var second = await StudentAsync(manager, guardian, name: "Queue B", guardianName: "Family Guardian");
        var lastMonth = CurrentMonth.AddMonths(-1);
        await ChargeAsync(first.Id, group, CurrentMonth, 40000);
        await ChargeAsync(second.Id, group, lastMonth, 30000);
        await ChargeAsync(second.Id, group, CurrentMonth, 30000);

        var opened = await ReadAsync<OpenedReminder>(await OpenAsync(manager, second.Id));

        Assert.Equal(WhatsApp(guardian), opened.Phone);
        Assert.Contains($"{first.FullName} و{second.FullName}", opened.Text, StringComparison.Ordinal);
        Assert.Contains("Family Guardian", opened.Text, StringComparison.Ordinal);
        Assert.Contains("1,000 ج.م", opened.Text, StringComparison.Ordinal);
        Assert.Contains(ReminderService.FormatMonths([lastMonth, CurrentMonth]), opened.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("{", opened.Text, StringComparison.Ordinal);

        // The answer carries the row as it is now, and the list shows the same.
        var last = opened.Row.Last;
        Assert.NotNull(last);
        Assert.Equal(100000, last.AmountPiasters);
        Assert.InRange(last.UndoSeconds, 1, 60);
        Assert.All(opened.Row.Students, s => Assert.True(s.Reminded));
        var listed = (await RowAsync(manager, first.Id))?.Last;
        Assert.NotNull(listed);
        Assert.Equal((last.Id, last.ByName, 100000), (listed.Id, listed.ByName, listed.AmountPiasters));

        // Another month is another list.
        Assert.Null((await RowAsync(manager, second.Id, lastMonth))?.Last);

        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        var entry = await db.GuardianReminders.Include(r => r.Students).SingleAsync(r => r.Id == last.Id);
        Assert.Equal((CurrentMonth, WhatsApp(guardian), 100000), (entry.Month, entry.Phone, entry.AmountPiasters));
        Assert.Equal(fixture.Users.AlnoorManager.Id, entry.RecordedByUserId);
        Assert.Equal(last.ByName, entry.RecordedByName);
        Assert.NotEmpty(entry.RecordedByName);
        Assert.Equal([first.Id, second.Id], entry.Students.Select(s => s.StudentId).Order());

        // The log is the record: nothing is added to the audit trail.
        var refs = new[] { first.Id, second.Id }.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToList();
        Assert.False(await db.AuditEntries.AnyAsync(e => e.Action == AuditActions.PaymentReminderSent && refs.Contains(e.EntityRef!)));
    }

    [Fact]
    public async Task A_family_no_message_can_reach_is_listed_and_cannot_be_opened()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var landline = "02" + Mobile("");
        var first = await StudentAsync(manager, landline);
        var second = await StudentAsync(manager, landline);
        var nobody = await StudentAsync(manager, null);
        await ChargeAsync(first.Id, group, CurrentMonth, 20000);
        await ChargeAsync(second.Id, group, CurrentMonth, 10000);
        await ChargeAsync(nobody.Id, group, CurrentMonth, 5000);

        var row = await RowAsync(manager, first.Id);
        Assert.NotNull(row);
        Assert.Null(row.WhatsAppNumber);
        Assert.Equal(landline, row.Phone);
        Assert.Equal(30000, row.RemainingPiasters);
        Assert.Equal(2, row.Students.Count);

        var alone = await RowAsync(manager, nobody.Id);
        Assert.NotNull(alone);
        Assert.Null(alone.Phone);
        Assert.Single(alone.Students);

        Assert.Equal([ErrorCodes.NoMobile], await ErrorCodesAsync(await OpenAsync(manager, first.Id), HttpStatusCode.Conflict, "phone"));
        Assert.Equal([ErrorCodes.NoMobile], await ErrorCodesAsync(await OpenAsync(manager, nobody.Id), HttpStatusCode.Conflict, "phone"));
    }

    [Fact]
    public async Task The_students_own_mobile_is_used_when_the_guardian_has_none()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var mobile = Mobile("012");
        var own = await StudentAsync(manager, "0223456789", phone: mobile);
        var sibling = await StudentAsync(manager, mobile);
        await ChargeAsync(own.Id, group, CurrentMonth, 20000);
        await ChargeAsync(sibling.Id, group, CurrentMonth, 10000);

        // One message per number, whoever's number it is on file.
        var row = await RowAsync(manager, own.Id);
        Assert.NotNull(row);
        Assert.Equal(WhatsApp(mobile), row.WhatsAppNumber);
        Assert.Equal(mobile, row.Phone);
        Assert.Equal(30000, row.RemainingPiasters);
    }

    [Fact]
    public async Task Only_families_who_owe_are_listed_or_opened()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var guardian = Mobile("015");
        var paid = await StudentAsync(manager, guardian);
        await ChargeAsync(paid.Id, group, CurrentMonth, 40000, paid: 40000);
        await ChargeAsync(paid.Id, group, CurrentMonth.AddMonths(1), 40000);

        Assert.Null(await RowAsync(manager, paid.Id));
        Assert.Equal([ErrorCodes.NothingOwed], await ErrorCodesAsync(await OpenAsync(manager, paid.Id), HttpStatusCode.Conflict, "student"));

        // The student the page knew has paid meanwhile, but a sibling still owes: the family is reminded.
        var sibling = await StudentAsync(manager, guardian);
        await ChargeAsync(sibling.Id, group, CurrentMonth, 25000);
        var opened = await ReadAsync<OpenedReminder>(await OpenAsync(manager, paid.Id));
        Assert.Equal([sibling.Id], opened.Row.Students.Select(s => s.Id));
        Assert.DoesNotContain(paid.FullName, opened.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reminder_sent_from_the_students_page_counts_for_that_student_only()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);
        var guardian = Mobile("010");
        var first = await StudentAsync(manager, guardian);
        var second = await StudentAsync(manager, guardian);
        await ChargeAsync(first.Id, group, CurrentMonth, 40000);
        await ChargeAsync(second.Id, group, CurrentMonth, 15000);

        await ReadAsync<PaymentReminder>(await manager.PostAsync($"/api/students/{first.Id}/payment-reminder"));

        // The row tells of that message, but the sibling it did not name is still to be reminded.
        var row = await RowAsync(manager, second.Id);
        Assert.NotNull(row);
        Assert.Equal(55000, row.RemainingPiasters);
        Assert.Equal(40000, row.Last?.AmountPiasters);
        Assert.True(row.Students.Single(s => s.Id == first.Id).Reminded);
        Assert.False(row.Students.Single(s => s.Id == second.Id).Reminded);

        // A second message of the same kind names the sibling: between them, everyone was reminded.
        await ReadAsync<PaymentReminder>(await manager.PostAsync($"/api/students/{second.Id}/payment-reminder"));
        row = await RowAsync(manager, second.Id);
        Assert.Equal(15000, row?.Last?.AmountPiasters);
        Assert.All(row!.Students, s => Assert.True(s.Reminded));
    }

    [Fact]
    public async Task Two_people_on_the_same_list_do_not_remind_a_family_twice()
    {
        using var manager = await ManagerAsync();
        using var employee = await EmployeeAsync();
        var group = await GroupAsync(manager);
        var student = await StudentAsync(manager, Mobile("010"));
        await ChargeAsync(student.Id, group, CurrentMonth, 40000);

        var first = await ReadAsync<OpenedReminder>(await OpenAsync(employee, student.Id));

        // The manager's page still shows the family as not reminded.
        Assert.Equal([ErrorCodes.AlreadyReminded], await ErrorCodesAsync(await OpenAsync(manager, student.Id), HttpStatusCode.Conflict, "reminder"));
        var row = await RowAsync(manager, student.Id);
        Assert.Equal(first.Row.Last?.Id, row?.Last?.Id);

        // Only the person who opened it is offered the undo.
        Assert.Equal(0, row?.Last?.UndoSeconds);

        // Having seen that reminder, reminding again is a choice.
        var again = await ReadAsync<OpenedReminder>(await OpenAsync(manager, student.Id, row?.Last?.Id));
        Assert.True(again.Row.Last?.Id > row?.Last?.Id);
    }

    [Fact]
    public async Task An_opened_reminder_can_be_undone_for_a_minute_by_who_opened_it()
    {
        using var manager = await ManagerAsync();
        using var employee = await EmployeeAsync();
        var group = await GroupAsync(manager);
        var student = await StudentAsync(manager, Mobile("010"));
        await ChargeAsync(student.Id, group, CurrentMonth, 40000);

        var opened = (await ReadAsync<OpenedReminder>(await OpenAsync(employee, student.Id))).Row.Last;
        Assert.NotNull(opened);
        Assert.Equal([ErrorCodes.UndoClosed], await ErrorCodesAsync(await UndoAsync(manager, opened.Id), HttpStatusCode.Conflict, "reminder"));
        Assert.Equal(HttpStatusCode.NoContent, await StatusAsync(await UndoAsync(employee, opened.Id)));
        Assert.Null((await RowAsync(employee, student.Id))?.Last);
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(await UndoAsync(employee, opened.Id)));

        // A page that still remembers the undone reminder can open a new one.
        var late = (await ReadAsync<OpenedReminder>(await OpenAsync(employee, student.Id, opened.Id))).Row.Last;
        Assert.NotNull(late);
        await using (var db = fixture.CreateDbContext(fixture.Centres.Alnoor))
        {
            (await db.GuardianReminders.SingleAsync(r => r.Id == late.Id)).CreatedAtUtc = DateTime.UtcNow.AddMinutes(-2);
            await db.SaveChangesAsync();
        }

        Assert.Equal([ErrorCodes.UndoClosed], await ErrorCodesAsync(await UndoAsync(employee, late.Id), HttpStatusCode.Conflict, "reminder"));
        var row = await RowAsync(employee, student.Id);
        Assert.Equal((late.Id, 0), (row?.Last?.Id, row?.Last?.UndoSeconds));
    }

    [Fact]
    public async Task Another_centres_families_and_reminders_do_not_exist_here()
    {
        using var manager = await ManagerAsync();
        int foreign;
        await using (var db = fixture.CreateDbContext(fixture.Centres.Mostakbal))
        {
            var reminder = new GuardianReminder
            {
                Month = CurrentMonth,
                Phone = WhatsApp(Mobile("010")),
                AmountPiasters = 100,
                RecordedByUserId = fixture.Users.MostakbalManager.Id,
                RecordedByName = "Other",
                Students = [new GuardianReminderStudent { StudentId = fixture.Mostakbal.StudentId }],
            };
            db.GuardianReminders.Add(reminder);
            await db.SaveChangesAsync();
            foreign = reminder.Id;
        }

        Assert.Null(await RowAsync(manager, fixture.Mostakbal.StudentId));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(await OpenAsync(manager, fixture.Mostakbal.StudentId)));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(await UndoAsync(manager, foreign)));

        await using var check = fixture.CreateDbContext(fixture.Centres.Mostakbal);
        Assert.True(await check.GuardianReminders.AnyAsync(r => r.Id == foreign));
    }

    [Fact]
    public async Task Months_that_are_not_due_yet_have_no_queue()
    {
        using var manager = await ManagerAsync();
        foreach (var month in new[] { Months.Format(CurrentMonth.AddMonths(1)), "2019-12", "2026-13", "" })
        {
            var path = $"/api/reminders?month={month}";
            Assert.Equal([ErrorCodes.OutOfRange], await ErrorCodesAsync(await manager.GetAsync(path), HttpStatusCode.BadRequest, "month"));
            Assert.Equal([ErrorCodes.OutOfRange], await ErrorCodesAsync(
                await manager.PostAsync(path, new { studentId = Own.StudentId }), HttpStatusCode.BadRequest, "month"));
        }
    }
}
