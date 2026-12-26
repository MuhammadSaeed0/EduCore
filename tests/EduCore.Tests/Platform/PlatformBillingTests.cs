using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Platform;

/// <summary>
/// What the platform bills centres: periods and payments, the state and days left, what is owed
/// and the month's totals. Platform admins on platform hosts only; a centre never sees it, not
/// even in its own audit trail. Each test creates its own centres.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PlatformBillingTests(ApiFixture fixture)
{
    private const string Centres = "/api/platform/centres";

    private static readonly DateOnly Today = new CentreClock(TimeProvider.System).Today;

    private async Task<BrowserSession> AdminAsync()
    {
        var browser = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync("admin@platform.test", TestUsers.Password);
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

    private static string Day(int fromToday) => Today.AddDays(fromToday).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<CentreDetail> CreateCentreAsync(BrowserSession admin, int planId = Plan.BasicId)
    {
        var slug = "b" + Guid.NewGuid().ToString("N")[..12];
        return await ReadAsync<CentreDetail>(
            await admin.PostAsync(Centres, new { slug, name = "Billing " + slug, hostName = slug + ".test", planId }),
            HttpStatusCode.Created);
    }

    private static Task<HttpResponseMessage> AddPeriodAsync(BrowserSession admin, int centre, int from, int to, int price = 50000, int planId = Plan.BasicId) =>
        admin.PostAsync($"{Centres}/{centre}/billing/periods", new { planId, pricePiasters = price, startsOn = Day(from), endsOn = Day(to), notes = "  yearly  " });

    private static Task<HttpResponseMessage> AddPaymentAsync(BrowserSession admin, int centre, int amount, int day = 0, int method = 1, string? reference = null) =>
        admin.PostAsync($"{Centres}/{centre}/billing/payments", new { amountPiasters = amount, paidOn = Day(day), method, reference });

    [Fact]
    public async Task Periods_set_the_state_days_left_and_what_is_owed()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin);

        var billing = await ReadAsync<CentreBilling>(await admin.GetAsync($"{Centres}/{centre.Id}/billing"));
        Assert.Equal((SubscriptionState.None, (int?)null, 0), (billing.Summary.State, billing.Summary.DaysLeft, billing.Summary.OwedPiasters));

        // Started 20 days ago, ends in 10: ending soon, owed in full.
        billing = await ReadAsync<CentreBilling>(await AddPeriodAsync(admin, centre.Id, -20, 10), HttpStatusCode.Created);
        var first = billing.Periods.Single();
        Assert.Equal(("yearly", 50000, Plan.BasicId), (first.Notes, first.PricePiasters, first.PlanId));
        Assert.Equal((SubscriptionState.EndingSoon, (int?)10, 50000), (billing.Summary.State, billing.Summary.DaysLeft, billing.Summary.OwedPiasters));
        Assert.Equal(Today.AddDays(10), billing.Summary.CoveredUntil);

        // Renewed straight after: covered for 40 days, the renewal not owed until it starts.
        billing = await ReadAsync<CentreBilling>(await AddPeriodAsync(admin, centre.Id, 11, 40), HttpStatusCode.Created);
        Assert.Equal((SubscriptionState.Active, (int?)40, 50000), (billing.Summary.State, billing.Summary.DaysLeft, billing.Summary.OwedPiasters));
        Assert.Equal([Today.AddDays(11), Today.AddDays(-20)], billing.Periods.Select(p => p.StartsOn));

        // Periods never overlap, and end on or after they start.
        Assert.Contains(ErrorCodes.Overlaps, await ErrorCodesAsync(await AddPeriodAsync(admin, centre.Id, 40, 60), HttpStatusCode.Conflict, "startsOn"));
        Assert.Contains(ErrorCodes.BeforeStart, await ErrorCodesAsync(await AddPeriodAsync(admin, centre.Id, 70, 60), HttpStatusCode.BadRequest, "endsOn"));
        Assert.Contains(ErrorCodes.OutOfRange, await ErrorCodesAsync(await AddPeriodAsync(admin, centre.Id, 70, 80, price: -1), HttpStatusCode.BadRequest, "pricePiasters"));
        Assert.Contains(ErrorCodes.NotFound, await ErrorCodesAsync(await AddPeriodAsync(admin, centre.Id, 70, 80, planId: 999), HttpStatusCode.BadRequest, "planId"));

        // A changed price changes what is owed; editing a period may keep its own days.
        billing = await ReadAsync<CentreBilling>(await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centre.Id}/billing/periods/{first.Id}",
            new { planId = Plan.FullId, pricePiasters = 60000, startsOn = Day(-20), endsOn = Day(10) }));
        Assert.Equal(60000, billing.Summary.OwedPiasters);
        Assert.Null(billing.Periods.Single(p => p.Id == first.Id).Notes);

        // Without the renewal it is ending soon again.
        var renewal = billing.Periods[0].Id;
        billing = await ReadAsync<CentreBilling>(await admin.SendAsync(HttpMethod.Delete, $"{Centres}/{centre.Id}/billing/periods/{renewal}", null));
        Assert.Equal((SubscriptionState.EndingSoon, (int?)10), (billing.Summary.State, billing.Summary.DaysLeft));

        // Another centre's period is not this centre's.
        var other = await CreateCentreAsync(admin);
        using var foreign = await admin.SendAsync(HttpMethod.Delete, $"{Centres}/{other.Id}/billing/periods/{first.Id}", null);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [Fact]
    public async Task A_centre_is_expired_after_its_last_period_and_upcoming_before_its_first()
    {
        using var admin = await AdminAsync();
        var expired = await CreateCentreAsync(admin);
        var upcoming = await CreateCentreAsync(admin);
        await ReadAsync<CentreBilling>(await AddPeriodAsync(admin, expired.Id, -40, -1), HttpStatusCode.Created);
        await ReadAsync<CentreBilling>(await AddPeriodAsync(admin, upcoming.Id, 1, 30), HttpStatusCode.Created);

        var overview = await ReadAsync<BillingOverview>(await admin.GetAsync("/api/platform/billing"));
        Assert.Equal(Today, overview.Today);
        var a = overview.Centres.Single(c => c.CentreId == expired.Id);
        Assert.Equal((SubscriptionState.Expired, (int?)-1, 50000), (a.State, a.DaysLeft, a.OwedPiasters));
        var b = overview.Centres.Single(c => c.CentreId == upcoming.Id);
        Assert.Equal((SubscriptionState.Upcoming, (int?)30, 0), (b.State, b.DaysLeft, b.OwedPiasters));

        // Fourteen days left is "ending soon"; fifteen is not.
        var fourteen = await CreateCentreAsync(admin);
        var fifteen = await CreateCentreAsync(admin);
        await ReadAsync<CentreBilling>(await AddPeriodAsync(admin, fourteen.Id, 0, 14), HttpStatusCode.Created);
        await ReadAsync<CentreBilling>(await AddPeriodAsync(admin, fifteen.Id, 0, 15), HttpStatusCode.Created);
        overview = await ReadAsync<BillingOverview>(await admin.GetAsync("/api/platform/billing"));
        Assert.Equal(SubscriptionState.EndingSoon, overview.Centres.Single(c => c.CentreId == fourteen.Id).State);
        Assert.Equal(SubscriptionState.Active, overview.Centres.Single(c => c.CentreId == fifteen.Id).State);
    }

    [Fact]
    public async Task Payments_lower_what_is_owed_and_count_in_the_month()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin);
        await ReadAsync<CentreBilling>(await AddPeriodAsync(admin, centre.Id, -5, 25, price: 120000), HttpStatusCode.Created);
        var before = await ReadAsync<BillingOverview>(await admin.GetAsync("/api/platform/billing"));
        Assert.Contains(before.Centres, c => c.CentreId == centre.Id && c.State == SubscriptionState.Active);

        var billing = await ReadAsync<CentreBilling>(await AddPaymentAsync(admin, centre.Id, 50000, method: 3, reference: " IP-778 "), HttpStatusCode.Created);
        var payment = billing.Payments.Single();
        Assert.Equal((50000, Today, EduCore.Domain.Billing.PaymentMethod.InstaPay, "IP-778", "Platform Admin"),
            (payment.AmountPiasters, payment.PaidOn, payment.Method, payment.Reference, payment.RecordedByName));
        Assert.Equal((70000, (DateOnly?)Today, (int?)50000), (billing.Summary.OwedPiasters, billing.Summary.LastPaymentOn, billing.Summary.LastPaymentPiasters));

        // Cash keeps no reference; paying ahead shows as a negative amount owed.
        billing = await ReadAsync<CentreBilling>(await AddPaymentAsync(admin, centre.Id, 100000, day: -1, reference: "ignored"), HttpStatusCode.Created);
        Assert.Null(billing.Payments.Single(p => p.AmountPiasters == 100000).Reference);
        Assert.Equal(-30000, billing.Summary.OwedPiasters);
        Assert.Equal(Today, billing.Summary.LastPaymentOn);

        var after = await ReadAsync<BillingOverview>(await admin.GetAsync("/api/platform/billing"));
        var monthStart = new DateOnly(Today.Year, Today.Month, 1);
        var expected = 50000 + (Today.AddDays(-1) >= monthStart ? 100000 : 0);
        Assert.Equal(expected, after.ReceivedThisMonthPiasters - before.ReceivedThisMonthPiasters);
        // Ends in 25 days: one of the renewals due within 30, at its price.
        Assert.True(after.RenewalsDue >= 1);
        Assert.True(after.RenewalsDuePiasters >= 120000);

        Assert.Contains(ErrorCodes.InFuture, await ErrorCodesAsync(await AddPaymentAsync(admin, centre.Id, 100, day: 1), HttpStatusCode.BadRequest, "paidOn"));
        Assert.Contains(ErrorCodes.OutOfRange, await ErrorCodesAsync(await AddPaymentAsync(admin, centre.Id, 0), HttpStatusCode.BadRequest, "amountPiasters"));
        Assert.Contains(ErrorCodes.OutOfRange, await ErrorCodesAsync(await AddPaymentAsync(admin, centre.Id, 100, method: 9), HttpStatusCode.BadRequest, "method"));

        billing = await ReadAsync<CentreBilling>(await admin.SendAsync(HttpMethod.Delete, $"{Centres}/{centre.Id}/billing/payments/{payment.Id}", null));
        Assert.Equal(20000, billing.Summary.OwedPiasters);
        Assert.Single(billing.Payments);
    }

    [Fact]
    public async Task Only_platform_admins_on_platform_hosts_reach_it_and_centres_never_see_it()
    {
        using var admin = await AdminAsync();
        var centre = await CreateCentreAsync(admin, Plan.FullId);
        await ReadAsync<CentreBilling>(await AddPeriodAsync(admin, centre.Id, -5, 25), HttpStatusCode.Created);
        await ReadAsync<CentreBilling>(await AddPaymentAsync(admin, centre.Id, 50000), HttpStatusCode.Created);

        // The centre's own manager, on the centre's own site.
        var email = $"manager@{centre.Slug}.test";
        await ReadAsync<ManagerView>(await admin.PostAsync($"{Centres}/{centre.Id}/managers",
            new { fullName = "Billing Manager", email, password = TestUsers.Password }), HttpStatusCode.Created);
        await fixture.KeepPasswordsAsync(centre.Slug + ".test");
        using var manager = new BrowserSession(fixture.Factory, centre.Slug + ".test");
        using (var login = await manager.LoginAsync(email, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        foreach (var url in new[] { "/api/platform/billing", $"{Centres}/{centre.Id}/billing" })
        {
            using var response = await manager.GetAsync(url);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using (var add = await AddPaymentAsync(manager, centre.Id, 100))
        {
            Assert.Equal(HttpStatusCode.NotFound, add.StatusCode);
        }

        using (var anonymous = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost))
        using (var response = await anonymous.GetAsync("/api/platform/billing"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // The platform's trail of the centre has every change; the centre's own trail has none.
        var trail = await ReadAsync<PagedResult<AuditItem>>(await admin.GetAsync($"{Centres}/{centre.Id}/audit"));
        Assert.Contains(trail.Items, i => i.Action == AuditActions.BillingPeriodAdded && i.ByPlatform);
        var paid = trail.Items.Single(i => i.Action == AuditActions.BillingPaymentAdded);
        Assert.Contains("\"amountPiasters\":50000", paid.Details, StringComparison.Ordinal);

        await ReadAsync<FeatureState>(await manager.SendAsync(HttpMethod.Put, $"/api/features/{FeatureKeys.AuditLog}", new { enabled = true }));
        var own = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit"));
        Assert.DoesNotContain(own.Items, i => i.Action.StartsWith(AuditActions.BillingPrefix, StringComparison.Ordinal));
        Assert.Contains(own.Items, i => i.Action == AuditActions.ManagerAdded);
        var platformArea = await ReadAsync<PagedResult<AuditItem>>(await manager.GetAsync("/api/audit?area=platform"));
        Assert.DoesNotContain(platformArea.Items, i => i.Action.StartsWith(AuditActions.BillingPrefix, StringComparison.Ordinal));
    }
}
