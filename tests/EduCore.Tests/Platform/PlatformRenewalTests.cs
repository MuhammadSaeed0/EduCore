using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Platform;

/// <summary>
/// Renewing a centre's subscription: what the next period offers, the receipt of a payment and the
/// periods it covers, the state shown in the centres list, and the WhatsApp reminder with its
/// wording. Platform accounts on platform hosts only. Each test creates its own centres; the
/// responses are read as plain records, as the site gets them.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PlatformRenewalTests(ApiFixture fixture)
{
    private const string Centres = "/api/platform/centres";
    private const string Settings = "/api/platform/billing/settings";

    private static readonly DateOnly Today = new CentreClock(TimeProvider.System).Today;

    private sealed record Centre(int Id, string Slug, string Name);

    private sealed record Renewal(int PlanId, string PlanCode, int PricePiasters, DateOnly StartsOn, DateOnly EndsOn, int? Months, int Days);

    private sealed record Payment(int Id, int AmountPiasters);

    private sealed record Period(int Id);

    private sealed record Billing(Renewal? Renewal, List<Period> Periods, List<Payment> Payments);

    private sealed record CoveredPeriod(string PlanCode, DateOnly StartsOn, DateOnly EndsOn, int PricePiasters, int AmountPiasters);

    private sealed record Receipt(
        int Number, string? IssuerName, string CentreName, string? CentrePhone, string? CentreAddress, int AmountPiasters, DateOnly PaidOn,
        int Method, string? Reference, string RecordedByName, List<CoveredPeriod> Periods, int AheadPiasters);

    private sealed record Standing(int State, int? DaysLeft);

    private sealed record ListedCentre(int Id, Standing Subscription);

    private sealed record Reminder(string Phone, string Text, string ManagerName);

    private sealed record SettingsView(string? IssuerName, string Template, bool IsDefault, string DefaultTemplate, List<string> Placeholders);

    private sealed record Entry(string Action, string? Details);

    private sealed record Page(List<Entry> Items);

    private async Task<BrowserSession> SignInAsync(string email = "admin@platform.test", string host = ApiFixture.PlatformHost)
    {
        await fixture.KeepPasswordsAsync(host);
        var browser = new BrowserSession(fixture.Factory, host);
        using var response = await browser.LoginAsync(email, TestUsers.Password);
        Assert.True(HttpStatusCode.OK == response.StatusCode, $"Sign-in as {email} failed: {response.StatusCode}");
        return browser;
    }

    private async Task<BrowserSession> PlatformAccountAsync(BrowserSession owner, string level)
    {
        var email = $"{level}-{Guid.NewGuid().ToString("N")[..12]}@platform.test";
        using (var add = await owner.PostAsync("/api/platform/accounts", new { fullName = "Account " + level, email, password = TestUsers.Password, level }))
        {
            Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        }

        return await SignInAsync(email);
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

    private static async Task<string[]> ErrorCodesAsync(HttpResponseMessage response, HttpStatusCode expected, string field)
    {
        using (response)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.True(expected == response.StatusCode, $"Expected {expected}, got {response.StatusCode}: {body}");
            using var json = JsonDocument.Parse(body);
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Shown(DateOnly day) => day.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private static async Task<Centre> CreateCentreAsync(BrowserSession admin, string? phone = null)
    {
        var slug = "r" + Guid.NewGuid().ToString("N")[..12];
        return await ReadAsync<Centre>(
            await admin.PostAsync(Centres, new { slug, name = "Renewal " + slug, hostName = slug + ".test", planId = Plan.BasicId, phone, address = "12 Test St" }),
            HttpStatusCode.Created);
    }

    private static async Task<Billing> AddPeriodAsync(BrowserSession admin, int centre, DateOnly from, DateOnly to, int price = 50000, int planId = Plan.BasicId) =>
        await ReadAsync<Billing>(
            await admin.PostAsync($"{Centres}/{centre}/billing/periods", new { planId, pricePiasters = price, startsOn = Iso(from), endsOn = Iso(to) }),
            HttpStatusCode.Created);

    /// <summary>Records a payment and returns its id: the newest one of the centre.</summary>
    private static async Task<int> PayAsync(BrowserSession admin, int centre, int amount, int day = 0, int method = 1, string? reference = null, string? notes = null)
    {
        var billing = await ReadAsync<Billing>(
            await admin.PostAsync($"{Centres}/{centre}/billing/payments", new { amountPiasters = amount, paidOn = Iso(Today.AddDays(day)), method, reference, notes }),
            HttpStatusCode.Created);
        return billing.Payments.Max(p => p.Id);
    }

    private static async Task<Receipt> ReceiptAsync(BrowserSession admin, int centre, int payment) =>
        await ReadAsync<Receipt>(await admin.GetAsync($"{Centres}/{centre}/billing/payments/{payment}"));

    private static Task<HttpResponseMessage> RemindAsync(BrowserSession by, int centre) =>
        by.PostAsync($"{Centres}/{centre}/billing/reminder", new { });

    private static async Task<int> AddManagerAsync(BrowserSession admin, Centre centre, string fullName, string? phone, string? email = null) =>
        (await ReadAsync<Period>(
            await admin.PostAsync($"{Centres}/{centre.Id}/managers", new { fullName, phone, email, password = TestUsers.Password }),
            HttpStatusCode.Created)).Id;

    private static string NewMobile() => "010" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);

    // ---- The next period ------------------------------------------------------------------------

    [Theory]
    // A month, whatever its number of days; a year; three months.
    [InlineData("2026-12-05", "2027-01-04", "2027-01-05", "2027-02-04", 1)]
    [InlineData("2027-02-01", "2027-02-28", "2027-03-01", "2027-03-31", 1)]
    [InlineData("2027-01-31", "2027-02-27", "2027-02-28", "2027-03-27", 1)]
    [InlineData("2026-03-10", "2027-03-09", "2027-03-10", "2028-03-09", 12)]
    [InlineData("2026-10-01", "2026-12-31", "2027-01-01", "2027-03-31", 3)]
    // Not whole months: as many days again.
    [InlineData("2026-12-01", "2026-12-10", "2026-12-11", "2026-12-20", null)]
    [InlineData("2026-12-01", "2026-12-01", "2026-12-02", "2026-12-02", null)]
    public async Task The_next_period_starts_the_day_after_and_is_as_long(string from, string to, string nextFrom, string nextTo, int? months)
    {
        using var admin = await SignInAsync();
        var centre = await CreateCentreAsync(admin);

        var none = await ReadAsync<Billing>(await admin.GetAsync($"{Centres}/{centre.Id}/billing"));
        Assert.Null(none.Renewal);

        DateOnly D(string day) => DateOnly.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var billing = await AddPeriodAsync(admin, centre.Id, D(from), D(to), price: 75050, planId: Plan.FullId);
        Assert.Equal(new Renewal(Plan.FullId, "full", 75050, D(nextFrom), D(nextTo), months, D(to).DayNumber - D(from).DayNumber + 1), billing.Renewal);

        // One click: what is offered is saved as it is, and the one after it is offered next.
        var offered = billing.Renewal!;
        billing = await AddPeriodAsync(admin, centre.Id, offered.StartsOn, offered.EndsOn, offered.PricePiasters, offered.PlanId);
        Assert.Equal(2, billing.Periods.Count);
        Assert.Equal(offered.EndsOn.AddDays(1), billing.Renewal!.StartsOn);
    }

    [Fact]
    public async Task The_next_period_follows_the_last_one_even_after_a_gap()
    {
        using var admin = await SignInAsync();
        var centre = await CreateCentreAsync(admin);
        await AddPeriodAsync(admin, centre.Id, Today.AddDays(20), Today.AddDays(29), price: 90000, planId: Plan.FullId);
        // Recorded later but earlier in time, with days uncovered between the two.
        var billing = await AddPeriodAsync(admin, centre.Id, Today.AddDays(-5), Today.AddDays(5), price: 40000);
        Assert.Equal((Today.AddDays(30), Today.AddDays(39), 90000, "full"),
            (billing.Renewal!.StartsOn, billing.Renewal.EndsOn, billing.Renewal.PricePiasters, billing.Renewal.PlanCode));
    }

    // ---- The receipt ----------------------------------------------------------------------------

    [Fact]
    public async Task A_receipt_shows_the_payment_and_the_periods_it_covers_oldest_first()
    {
        using var admin = await SignInAsync();
        var centre = await CreateCentreAsync(admin, "0225551234");
        await AddPeriodAsync(admin, centre.Id, Today.AddDays(-60), Today.AddDays(-31), price: 50000);
        await AddPeriodAsync(admin, centre.Id, Today.AddDays(-30), Today.AddDays(-20), price: 0);
        await AddPeriodAsync(admin, centre.Id, Today.AddDays(-19), Today.AddDays(10), price: 60000, planId: Plan.FullId);

        var part = await PayAsync(admin, centre.Id, 20000, day: -40, notes: "internal note");
        var over = await PayAsync(admin, centre.Id, 40000, day: -2, method: 3, reference: "IP-55");
        var ahead = await PayAsync(admin, centre.Id, 80000);

        var receipt = await ReceiptAsync(admin, centre.Id, part);
        Assert.Equal((part, centre.Name, "0225551234", "12 Test St", 20000, Today.AddDays(-40), 1, "Platform Admin", 0),
            (receipt.Number, receipt.CentreName, receipt.CentrePhone, receipt.CentreAddress, receipt.AmountPiasters, receipt.PaidOn, receipt.Method, receipt.RecordedByName, receipt.AheadPiasters));
        Assert.Equal([new CoveredPeriod("basic", Today.AddDays(-60), Today.AddDays(-31), 50000, 20000)], receipt.Periods);

        // The rest of the first period, then the start of the next one that costs something.
        receipt = await ReceiptAsync(admin, centre.Id, over);
        Assert.Equal(("IP-55", 3, 0), (receipt.Reference, receipt.Method, receipt.AheadPiasters));
        Assert.Equal(
            [
                new CoveredPeriod("basic", Today.AddDays(-60), Today.AddDays(-31), 50000, 30000),
                new CoveredPeriod("full", Today.AddDays(-19), Today.AddDays(10), 60000, 10000),
            ],
            receipt.Periods);

        // More than everything recorded: the rest is paid ahead.
        receipt = await ReceiptAsync(admin, centre.Id, ahead);
        Assert.Equal(50000, Assert.Single(receipt.Periods).AmountPiasters);
        Assert.Equal(30000, receipt.AheadPiasters);

        // What the platform wrote for itself stays out of the paper the centre gets.
        var raw = await (await admin.GetAsync($"{Centres}/{centre.Id}/billing/payments/{part}")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("internal note", raw, StringComparison.Ordinal);

        // Another centre's payment is not this centre's.
        var other = await CreateCentreAsync(admin);
        using var foreign = await admin.GetAsync($"{Centres}/{other.Id}/billing/payments/{part}");
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    // ---- The centres list -----------------------------------------------------------------------

    [Fact]
    public async Task The_centres_list_has_the_same_state_as_the_billing_page()
    {
        using var admin = await SignInAsync();
        var none = await CreateCentreAsync(admin);
        var soon = await CreateCentreAsync(admin);
        var later = await CreateCentreAsync(admin);
        var expired = await CreateCentreAsync(admin);
        var renewed = await CreateCentreAsync(admin);
        await AddPeriodAsync(admin, soon.Id, Today, Today.AddDays(14));
        await AddPeriodAsync(admin, later.Id, Today, Today.AddDays(15));
        await AddPeriodAsync(admin, expired.Id, Today.AddDays(-30), Today.AddDays(-3));
        await AddPeriodAsync(admin, renewed.Id, Today.AddDays(-30), Today.AddDays(3));
        await AddPeriodAsync(admin, renewed.Id, Today.AddDays(4), Today.AddDays(33));

        var list = (await ReadAsync<List<ListedCentre>>(await admin.GetAsync(Centres))).ToDictionary(c => c.Id, c => c.Subscription);
        Assert.Equal(new Standing(0, null), list[none.Id]);
        Assert.Equal(new Standing(2, 14), list[soon.Id]);
        Assert.Equal(new Standing(1, 15), list[later.Id]);
        Assert.Equal(new Standing(3, -3), list[expired.Id]);
        Assert.Equal(new Standing(1, 33), list[renewed.Id]);
    }

    // ---- The WhatsApp reminder ------------------------------------------------------------------

    [Fact]
    public async Task The_reminder_goes_to_the_owners_mobile_and_is_recorded_for_the_platform_only()
    {
        using var admin = await SignInAsync();
        var centre = await CreateCentreAsync(admin, "01099999999");
        Assert.Contains("no_subscription", await ErrorCodesAsync(await RemindAsync(admin, centre.Id), HttpStatusCode.Conflict, "subscription"));

        var end = Today.AddDays(9);
        var billing = await AddPeriodAsync(admin, centre.Id, end.AddDays(-9), end, price: 125050);

        // Nobody to write to: the centre's own number may be answered by anyone, so it is not used.
        Assert.Contains("no_manager_mobile", await ErrorCodesAsync(await RemindAsync(admin, centre.Id), HttpStatusCode.Conflict, "phone"));
        var email = $"owner@{centre.Slug}.test";
        var owner = await AddManagerAsync(admin, centre, "Owner Without Mobile", null, email);
        Assert.Contains("no_manager_mobile", await ErrorCodesAsync(await RemindAsync(admin, centre.Id), HttpStatusCode.Conflict, "phone"));

        var second = NewMobile();
        var secondId = await AddManagerAsync(admin, centre, "Second Manager", second);
        var reminder = await ReadAsync<Reminder>(await RemindAsync(admin, centre.Id));
        Assert.Equal(("2" + second, "Second Manager"), (reminder.Phone, reminder.ManagerName));
        Assert.Contains("Second Manager", reminder.Text, StringComparison.Ordinal);
        Assert.Contains(centre.Name, reminder.Text, StringComparison.Ordinal);
        Assert.Contains(Shown(end), reminder.Text, StringComparison.Ordinal);
        Assert.Contains("1,250.50 ج.م", reminder.Text, StringComparison.Ordinal);
        Assert.Contains(Shown(billing.Renewal!.StartsOn), reminder.Text, StringComparison.Ordinal);
        Assert.Contains(Shown(billing.Renewal.EndsOn), reminder.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("{", reminder.Text, StringComparison.Ordinal);

        // The owner comes first once they have a mobile; a stopped manager is passed over.
        var mobile = NewMobile();
        using (var edit = await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/managers/{owner}", new { fullName = "The Owner", email, phone = mobile }))
        {
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
        }

        Assert.Equal("The Owner", (await ReadAsync<Reminder>(await RemindAsync(admin, centre.Id))).ManagerName);
        using (var stop = await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/managers/{secondId}/owner", new { }))
        {
            Assert.Equal(HttpStatusCode.OK, stop.StatusCode);
        }

        Assert.Equal("Second Manager", (await ReadAsync<Reminder>(await RemindAsync(admin, centre.Id))).ManagerName);

        // In the platform's trail of the centre, never in the centre's own.
        var trail = await ReadAsync<Page>(await admin.GetAsync($"{Centres}/{centre.Id}/audit"));
        Assert.Equal(3, trail.Items.Count(i => i.Action == "platform.billing_reminder_sent"));
        using var manager = await SignInAsync(email, centre.Slug + ".test");
        using (var plan = await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/plan", new { planId = Plan.FullId }))
        {
            Assert.Equal(HttpStatusCode.OK, plan.StatusCode);
        }

        using (var on = await manager.SendAsync(HttpMethod.Put, $"/api/features/{FeatureKeys.AuditLog}", new { enabled = true }))
        {
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }

        var own = await ReadAsync<Page>(await manager.GetAsync("/api/audit"));
        Assert.NotEmpty(own.Items);
        Assert.DoesNotContain(own.Items, i => i.Action.StartsWith("platform.billing_", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_wording_and_the_issuer_are_the_platforms_to_change()
    {
        using var admin = await SignInAsync();
        var centre = await CreateCentreAsync(admin);
        await AddPeriodAsync(admin, centre.Id, Today.AddDays(-9), Today);
        await AddManagerAsync(admin, centre, "Wording Manager", NewMobile());
        var payment = await PayAsync(admin, centre.Id, 50000);

        var settings = await ReadAsync<SettingsView>(await admin.GetAsync(Settings));
        Assert.Equal((null, true, settings.DefaultTemplate), (settings.IssuerName, settings.IsDefault, settings.Template));
        Assert.All(settings.Placeholders, p => Assert.Matches("^{[^{}]+}$", p));
        try
        {
            settings = await ReadAsync<SettingsView>(await admin.SendAsync(HttpMethod.Put, Settings, new
            {
                issuerName = "  Edu Company ",
                template = "Dear {اسم_المدير}\r\nowed {المستحق}\r\n{اسم_الجهة}  ",
            }));
            Assert.Equal(("Edu Company", false, "Dear {اسم_المدير}\nowed {المستحق}\n{اسم_الجهة}"), (settings.IssuerName, settings.IsDefault, settings.Template));

            // Paid in full: nothing owed. The receipt carries the same name.
            var reminder = await ReadAsync<Reminder>(await RemindAsync(admin, centre.Id));
            Assert.Equal("Dear Wording Manager\nowed 0 ج.م\nEdu Company", reminder.Text);
            Assert.Equal("Edu Company", (await ReceiptAsync(admin, centre.Id, payment)).IssuerName);

            Assert.Contains(ErrorCodes.TooLong, await ErrorCodesAsync(
                await admin.SendAsync(HttpMethod.Put, Settings, new { template = new string('x', 1001) }), HttpStatusCode.BadRequest, "template"));
            Assert.Contains(ErrorCodes.TooLong, await ErrorCodesAsync(
                await admin.SendAsync(HttpMethod.Put, Settings, new { issuerName = new string('x', 151) }), HttpStatusCode.BadRequest, "issuerName"));
        }
        finally
        {
            settings = await ReadAsync<SettingsView>(await admin.SendAsync(HttpMethod.Put, Settings, new { issuerName = " ", template = "" }));
        }

        Assert.Equal((null, true, settings.DefaultTemplate), (settings.IssuerName, settings.IsDefault, settings.Template));
    }

    // ---- Who may ---------------------------------------------------------------------------------

    [Fact]
    public async Task Operators_remind_viewers_only_look_and_centres_never_reach_it()
    {
        using var owner = await SignInAsync();
        var centre = await CreateCentreAsync(owner);
        await AddPeriodAsync(owner, centre.Id, Today.AddDays(-9), Today.AddDays(9));
        var mobile = NewMobile();
        var email = $"manager@{centre.Slug}.test";
        await AddManagerAsync(owner, centre, "Access Manager", mobile, email);
        var payment = await PayAsync(owner, centre.Id, 100);
        var receipt = $"{Centres}/{centre.Id}/billing/payments/{payment}";

        using (var operatorSession = await PlatformAccountAsync(owner, PlatformLevels.Centres))
        {
            await ReadAsync<Reminder>(await RemindAsync(operatorSession, centre.Id));
            using var get = await operatorSession.GetAsync(Settings);
            Assert.Equal(HttpStatusCode.Forbidden, get.StatusCode);
            using var put = await operatorSession.SendAsync(HttpMethod.Put, Settings, new { template = "x" });
            Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
        }

        using (var viewer = await PlatformAccountAsync(owner, PlatformLevels.Viewer))
        {
            await ReadAsync<Receipt>(await viewer.GetAsync(receipt));
            using var remind = await RemindAsync(viewer, centre.Id);
            Assert.Equal(HttpStatusCode.Forbidden, remind.StatusCode);
        }

        // The centre's own manager gets "not found", someone not signed in "sign in first".
        using var manager = await SignInAsync(email, centre.Slug + ".test");
        using var anonymous = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        foreach (var url in new[] { receipt, Settings, Centres })
        {
            using var asManager = await manager.GetAsync(url);
            Assert.Equal(HttpStatusCode.NotFound, asManager.StatusCode);
            using var asNobody = await anonymous.GetAsync(url);
            Assert.Equal(HttpStatusCode.Unauthorized, asNobody.StatusCode);
        }

        using var managerReminds = await RemindAsync(manager, centre.Id);
        Assert.Equal(HttpStatusCode.NotFound, managerReminds.StatusCode);
    }
}
