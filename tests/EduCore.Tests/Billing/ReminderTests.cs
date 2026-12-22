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
/// WhatsApp payment reminders: the server builds the text from what the student owes up to this
/// month, picks a mobile number WhatsApp can reach, records the reminder, and uses the centre's
/// own wording when the manager wrote one.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ReminderTests(ApiFixture fixture)
{
    private CentreData Own => fixture.Alnoor;

    private static DateOnly CurrentMonth => Months.Start(new CentreClock(TimeProvider.System).Today);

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

    private static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 9)];

    private static string Mobile(string prefix) => prefix + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);

    private async Task<int> StudentAsync(BrowserSession manager, string? phone, string? guardianPhone, string? guardianName = "Reminder Guardian") =>
        (await ReadAsync<StudentView>(
            await manager.PostAsync("/api/students", new { fullName = Unique("Reminder Student"), gradeId = Own.GradeId, phone, guardianPhone, guardianName }),
            HttpStatusCode.Created)).Id;

    private async Task<int> GroupAsync(BrowserSession manager)
    {
        var teacher = (await ReadAsync<TeacherView>(await manager.PostAsync("/api/teachers", new { fullName = Unique("Reminder Teacher") }), HttpStatusCode.Created)).Id;
        return (await ReadAsync<GroupView>(await manager.PostAsync("/api/groups", new
        {
            name = Unique("Reminder Group"),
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
            CreatedAtUtc = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    private async Task<string> CentreNameAsync()
    {
        await using var db = fixture.CreateDbContext();
        return await db.Centres.Where(c => c.Id == fixture.Centres.Alnoor.Id).Select(c => c.Name).SingleAsync();
    }

    [Fact]
    public async Task A_reminder_asks_for_what_is_owed_up_to_this_month_and_is_recorded()
    {
        using var manager = await ManagerAsync();
        var guardianPhone = Mobile("010");
        var student = await StudentAsync(manager, Mobile("011"), guardianPhone);
        var group = await GroupAsync(manager);
        var lastMonth = CurrentMonth.AddMonths(-1);
        await ChargeAsync(student, group, CurrentMonth.AddMonths(-2), 60000, paid: 60000);
        await ChargeAsync(student, group, lastMonth, 50000);
        await ChargeAsync(student, group, CurrentMonth, 60000, discount: 5000, paid: 10000);
        await ChargeAsync(student, group, CurrentMonth.AddMonths(1), 60000);

        using var employee = await EmployeeAsync();
        var reminder = await ReadAsync<PaymentReminder>(await employee.PostAsync($"/api/students/{student}/payment-reminder"), HttpStatusCode.OK);

        Assert.Equal("20" + guardianPhone[1..], reminder.Phone);
        Assert.Equal(95000, reminder.RemainingPiasters);
        var name = await ReadAsync<StudentView>(await manager.GetAsync($"/api/students/{student}"), HttpStatusCode.OK);
        Assert.Contains(name.FullName, reminder.Text, StringComparison.Ordinal);
        Assert.Contains("Reminder Guardian", reminder.Text, StringComparison.Ordinal);
        Assert.Contains("950 ج.م", reminder.Text, StringComparison.Ordinal);
        Assert.Contains(ReminderService.FormatMonths([lastMonth, CurrentMonth]), reminder.Text, StringComparison.Ordinal);
        Assert.Contains(await CentreNameAsync(), reminder.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("{", reminder.Text, StringComparison.Ordinal);

        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        var entry = await db.AuditEntries.SingleAsync(e => e.Action == AuditActions.PaymentReminderSent && e.EntityRef == student.ToString(CultureInfo.InvariantCulture));
        Assert.Contains("95000", entry.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reminder_goes_to_a_mobile_and_only_for_money_owed()
    {
        using var manager = await ManagerAsync();
        var group = await GroupAsync(manager);

        // A landline for the guardian: the student's own mobile is used instead.
        var studentMobile = Mobile("012");
        var landline = await StudentAsync(manager, studentMobile, "0223456789");
        await ChargeAsync(landline, group, CurrentMonth, 40000);
        var reminder = await ReadAsync<PaymentReminder>(await manager.PostAsync($"/api/students/{landline}/payment-reminder"), HttpStatusCode.OK);
        Assert.Equal("20" + studentMobile[1..], reminder.Phone);

        // No mobile at all.
        var noMobile = await StudentAsync(manager, null, "0223456789");
        await ChargeAsync(noMobile, group, CurrentMonth, 40000);
        Assert.Equal([ErrorCodes.NoMobile], await ErrorCodesAsync(await manager.PostAsync($"/api/students/{noMobile}/payment-reminder"), HttpStatusCode.Conflict, "phone"));

        // Nothing owed up to this month (paid, or only next month's charge).
        var paid = await StudentAsync(manager, null, Mobile("015"));
        await ChargeAsync(paid, group, CurrentMonth, 40000, paid: 40000);
        await ChargeAsync(paid, group, CurrentMonth.AddMonths(1), 40000);
        Assert.Equal([ErrorCodes.NothingOwed], await ErrorCodesAsync(await manager.PostAsync($"/api/students/{paid}/payment-reminder"), HttpStatusCode.Conflict, "student"));

        // Another centre's student is not found, and nothing is recorded for it.
        using var other = await manager.PostAsync($"/api/students/{fixture.Mostakbal.StudentId}/payment-reminder");
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    [Fact]
    public async Task Managers_choose_the_wording_and_employees_cannot()
    {
        using var manager = await ManagerAsync();
        using var employee = await EmployeeAsync();
        foreach (var (method, body) in new (HttpMethod, object?)[] { (HttpMethod.Get, null), (HttpMethod.Put, new { template = "x" }) })
        {
            using var refused = await employee.SendAsync(method, "/api/reminders/template", body);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        var group = await GroupAsync(manager);
        var student = await StudentAsync(manager, null, Mobile("010"), guardianName: null);
        await ChargeAsync(student, group, CurrentMonth, 30000);
        try
        {
            var start = await ReadAsync<ReminderTemplateView>(await manager.GetAsync("/api/reminders/template"), HttpStatusCode.OK);
            Assert.True(start.IsDefault);
            Assert.Equal(ReminderService.DefaultTemplate, start.Template);

            var own = $"  أهلًا {ReminderService.GuardianName}،\r\n{ReminderService.StudentName} عليه {ReminderService.Amount}  \r\n";
            var saved = await ReadAsync<ReminderTemplateView>(await manager.SendAsync(HttpMethod.Put, "/api/reminders/template", new { template = own }), HttpStatusCode.OK);
            Assert.False(saved.IsDefault);
            Assert.Equal($"أهلًا {ReminderService.GuardianName}،\n{ReminderService.StudentName} عليه {ReminderService.Amount}", saved.Template);

            // No guardian name: the greeting line is tidied, not left with a dangling comma.
            var reminder = await ReadAsync<PaymentReminder>(await employee.PostAsync($"/api/students/{student}/payment-reminder"), HttpStatusCode.OK);
            Assert.StartsWith("أهلًا\n", reminder.Text, StringComparison.Ordinal);
            Assert.EndsWith("عليه 300 ج.م", reminder.Text, StringComparison.Ordinal);

            Assert.Equal([ErrorCodes.TooLong], await ErrorCodesAsync(
                await manager.SendAsync(HttpMethod.Put, "/api/reminders/template", new { template = new string('x', 1001) }), HttpStatusCode.BadRequest, "template"));

            var back = await ReadAsync<ReminderTemplateView>(await manager.SendAsync(HttpMethod.Put, "/api/reminders/template", new { template = "  " }), HttpStatusCode.OK);
            Assert.True(back.IsDefault);
            await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
            Assert.Equal(2, await db.AuditEntries.CountAsync(e => e.Action == AuditActions.ReminderTemplateSet && e.CreatedAtUtc > DateTime.UtcNow.AddMinutes(-5)));
        }
        finally
        {
            using var reset = await manager.SendAsync(HttpMethod.Put, "/api/reminders/template", new { template = "" });
        }
    }

    [Theory]
    [InlineData("01012345678", "201012345678")]
    [InlineData("01512345678", "201512345678")]
    [InlineData("966501234567", "966501234567")]
    [InlineData("0223456789", null)]
    [InlineData("01312345678", null)]
    [InlineData(null, null)]
    public void Stored_phones_become_WhatsApp_numbers(string? phone, string? expected) =>
        Assert.Equal(expected, ReminderService.WhatsAppNumber(phone));

    [Fact]
    public void Months_and_amounts_read_like_the_screens()
    {
        Assert.Equal("ديسمبر 2026", ReminderService.FormatMonths([new(2026, 12, 1)]));
        Assert.Equal("نوفمبر وديسمبر 2026", ReminderService.FormatMonths([new(2026, 11, 1), new(2026, 12, 1)]));
        Assert.Equal("ديسمبر 2025 ويناير 2026", ReminderService.FormatMonths([new(2025, 12, 1), new(2026, 1, 1)]));
        Assert.Equal("الشهور من سبتمبر 2026 إلى ديسمبر 2026",
            ReminderService.FormatMonths([new(2026, 9, 1), new(2026, 10, 1), new(2026, 11, 1), new(2026, 12, 1)]));
        Assert.Equal("600 ج.م", ReminderService.FormatMoney(60000));
        Assert.Equal("1,250.50 ج.م", ReminderService.FormatMoney(125050));
        Assert.Equal("275.05 ج.م", ReminderService.FormatMoney(27505));
    }

    [Fact]
    public void Empty_values_leave_no_dangling_separators()
    {
        var text = ReminderService.Render(ReminderService.DefaultTemplate, new Dictionary<string, string>
        {
            [ReminderService.GuardianName] = "",
            [ReminderService.StudentName] = "سارة",
            [ReminderService.Amount] = "500 ج.م",
            [ReminderService.MonthsOwed] = "ديسمبر 2026",
            [ReminderService.CentreName] = "سنتر تجربة",
            [ReminderService.CentrePhone] = "",
        });
        var lines = text.Split('\n');
        Assert.Equal("السلام عليكم", lines[0]);
        Assert.Equal("سنتر تجربة", lines[^1]);
        Assert.Contains("على سارة مبلغ 500 ج.م عن ديسمبر 2026.", text, StringComparison.Ordinal);
    }
}
