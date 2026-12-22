using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using EduCore.Domain.Billing;
using EduCore.Infrastructure.Academics;
using EduCore.Infrastructure.Billing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Billing;

/// <summary>
/// The payments list: a search box (receipt number, any part of a phone, or a name), the total
/// received over every matching payment with voided receipts never counted, and a filter by who
/// received the money. Another centre's payments never show or count.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PaymentSearchTests(ApiFixture fixture)
{
    private static string Today => new CentreClock(TimeProvider.System).Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly CurrentMonth => Months.Start(new CentreClock(TimeProvider.System).Today);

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

    /// <summary>Letters only, so the search box reads it as a name and never as a phone.</summary>
    private static string LetterTag() => string.Concat(Guid.NewGuid().ToString("N")[..6].Select(c => (char)('a' + Convert.ToInt32(c.ToString(), 16))));

    private static string Mobile(string prefix) => prefix + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);

    private static async Task<int> StudentAsync(BrowserSession manager, CentreData centre, string name, string? phone = null, string? guardianPhone = null) =>
        (await ReadAsync<StudentView>(
            await manager.PostAsync("/api/students", new { fullName = name, gradeId = centre.GradeId, phone, guardianPhone, guardianName = guardianPhone is null ? null : "Search Guardian" }),
            HttpStatusCode.Created)).Id;

    private static async Task<int> GroupAsync(BrowserSession manager, CentreData centre) =>
        (await ReadAsync<GroupView>(await manager.PostAsync("/api/groups", new
        {
            name = $"Payments Group {LetterTag()}",
            subjectId = centre.SubjectId,
            gradeId = centre.GradeId,
            teacherId = centre.TeacherId,
            monthlyFeePiasters = 50000,
        }), HttpStatusCode.Created)).Id;

    /// <summary>A charge written directly, so no other student's month is generated.</summary>
    private async Task<int> ChargeAsync(Domain.Centres.Centre centre, int studentId, int groupId)
    {
        await using var db = fixture.CreateDbContext(centre);
        var charge = new MonthlyCharge { StudentId = studentId, GroupId = groupId, Month = CurrentMonth, AmountPiasters = 50000, CreatedAtUtc = DateTime.UtcNow };
        db.MonthlyCharges.Add(charge);
        await db.SaveChangesAsync();
        return charge.Id;
    }

    private static async Task<PaymentView> PayAsync(BrowserSession browser, int studentId, int chargeId, int amount) =>
        await ReadAsync<PaymentView>(
            await browser.PostAsync("/api/payments", new { studentId, allocations = new[] { new { chargeId, amountPiasters = amount } } }),
            HttpStatusCode.Created);

    private static async Task<PaymentPage> ListAsync(BrowserSession browser, string query) =>
        await ReadAsync<PaymentPage>(await browser.GetAsync($"/api/payments?from={Today}&to={Today}&pageSize=200&{query}"));

    private static int[] Receipts(PaymentPage page) => [.. page.Items.Select(p => p.ReceiptNumber).Order()];

    [Fact]
    public async Task Search_finds_a_receipt_a_phone_part_or_a_name_and_the_total_skips_voided_receipts()
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using var employee = await SignInAsync("alnoor.test", "01000000002");
        var tag = LetterTag();
        var guardianPhone = Mobile("010");
        var studentPhone = Mobile("012");
        var group = await GroupAsync(manager, fixture.Alnoor);
        var guarded = await StudentAsync(manager, fixture.Alnoor, $"Payer Guardian {tag}", guardianPhone: guardianPhone);
        var own = await StudentAsync(manager, fixture.Alnoor, $"Payer Own {tag}", phone: studentPhone);
        var guardedCharge = await ChargeAsync(fixture.Centres.Alnoor, guarded, group);
        var ownCharge = await ChargeAsync(fixture.Centres.Alnoor, own, group);

        var first = await PayAsync(manager, guarded, guardedCharge, 20000);
        var second = await PayAsync(employee, own, ownCharge, 30000);
        var voided = await PayAsync(manager, guarded, guardedCharge, 10050);
        await ReadAsync<PaymentView>(await manager.PostAsync($"/api/payments/{voided.Id}/void", new { reason = "Wrong amount" }));

        // A name: voided receipts are listed but never counted.
        var named = await ListAsync(employee, $"search={tag.ToUpperInvariant()}");
        Assert.Equal(new[] { first.ReceiptNumber, second.ReceiptNumber, voided.ReceiptNumber }.Order(), Receipts(named));
        Assert.Equal(50000, named.AmountPiasters);
        var valid = await ListAsync(employee, $"search={tag}&includeVoided=false");
        Assert.Equal(new[] { first.ReceiptNumber, second.ReceiptNumber }.Order(), Receipts(valid));
        Assert.Equal(50000, valid.AmountPiasters);

        // A receipt number finds exactly that receipt.
        var receipt = await ListAsync(employee, $"search={second.ReceiptNumber}");
        Assert.Equal([second.ReceiptNumber], Receipts(receipt));
        Assert.Equal(30000, receipt.AmountPiasters);
        var arabic = string.Concat(second.ReceiptNumber.ToString(CultureInfo.InvariantCulture).Select(c => (char)('٠' + (c - '0'))));
        Assert.Equal([second.ReceiptNumber], Receipts(await ListAsync(employee, $"search={Uri.EscapeDataString(arabic)}")));

        // Part of the guardian's phone, spaced; the student's own phone with +20.
        var middle = guardianPhone[3..9];
        var byGuardian = await ListAsync(employee, $"search={Uri.EscapeDataString($"{middle[..3]} {middle[3..]}")}");
        Assert.Equal(new[] { first.ReceiptNumber, voided.ReceiptNumber }.Order(), Receipts(byGuardian));
        Assert.Equal(20000, byGuardian.AmountPiasters);
        var byOwn = await ListAsync(employee, $"search={Uri.EscapeDataString("+20" + studentPhone[1..])}");
        Assert.Equal([second.ReceiptNumber], Receipts(byOwn));

        // Who received the money: both are offered, and the filter works with the search.
        var employeeId = Assert.Single(named.Recorders, r => r.Name == "Alnoor Employee").UserId;
        Assert.Contains(named.Recorders, r => r.UserId != employeeId);
        var theirs = await ListAsync(manager, $"search={tag}&recordedBy={employeeId}");
        Assert.Equal([second.ReceiptNumber], Receipts(theirs));
        Assert.Equal(30000, theirs.AmountPiasters);
        Assert.Contains(theirs.Recorders, r => r.UserId != employeeId);

        // Outside the period nothing matches.
        var yesterday = new CentreClock(TimeProvider.System).Today.AddDays(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var before = await ReadAsync<PaymentPage>(await employee.GetAsync($"/api/payments?to={yesterday}&search={tag}"));
        Assert.Empty(before.Items);
        Assert.Equal(0, before.AmountPiasters);
    }

    [Fact]
    public async Task Another_centres_payments_never_show_or_count()
    {
        using var mostakbal = await SignInAsync("mostakbal.test", "manager@mostakbal.test");
        var tag = LetterTag();
        var group = await GroupAsync(mostakbal, fixture.Mostakbal);
        var student = await StudentAsync(mostakbal, fixture.Mostakbal, $"Their Payer {tag}", guardianPhone: Mobile("011"));
        var charge = await ChargeAsync(fixture.Centres.Mostakbal, student, group);
        await PayAsync(mostakbal, student, charge, 40000);
        Assert.Equal(40000, (await ListAsync(mostakbal, $"search={tag}")).AmountPiasters);

        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        var ours = await ListAsync(manager, $"search={tag}");
        Assert.Empty(ours.Items);
        Assert.Equal(0, ours.AmountPiasters);
        var all = await ListAsync(manager, string.Empty);
        Assert.DoesNotContain(all.Items, p => p.StudentId == student);
        Assert.DoesNotContain(all.Recorders, r => r.Name.Contains("Mostakbal", StringComparison.OrdinalIgnoreCase));
    }
}
