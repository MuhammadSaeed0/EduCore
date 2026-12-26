using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Identity;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Tests.Students;

/// <summary>
/// The read-only link of a student's monthly report: only its hash is kept, it opens without
/// signing in on its own centre's site and nowhere else, until it ends or a manager stops it.
/// Each test creates its own centre.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed partial class ReportLinkTests(ApiFixture fixture)
{
    private const string Month = "2026-09";

    private sealed record Centre(EduCore.Domain.Centres.Centre Entity, string Host, CentreData Data, BrowserSession Manager, BrowserSession Employee) : IDisposable
    {
        public void Dispose()
        {
            Manager.Dispose();
            Employee.Dispose();
        }
    }

    [Fact]
    public async Task Staff_get_a_message_with_a_new_link_and_only_its_hash_is_kept()
    {
        using var centre = await CentreAsync();
        var before = DateTime.UtcNow;

        var first = await SendAsync(centre.Employee, centre.Data.StudentId);
        var second = await SendAsync(centre.Employee, centre.Data.StudentId);

        Assert.Equal("201200000001", first.Phone);
        Assert.StartsWith($"https://{centre.Host}/r/", first.Url, StringComparison.Ordinal);
        Assert.Contains(first.Url, first.Text.Split('\n'));
        Assert.Contains("Link Student", first.Text, StringComparison.Ordinal);
        Assert.Contains("سبتمبر 2026", first.Text, StringComparison.Ordinal);
        Assert.Contains(centre.Entity.Name, first.Text, StringComparison.Ordinal);
        Assert.InRange(first.ExpiresAtUtc, before.AddDays(30).AddMinutes(-1), DateTime.UtcNow.AddDays(30).AddMinutes(1));

        // 32 random bytes, new each time, and a link WhatsApp does not cut short at its last character.
        var token = Token(first);
        Assert.NotEqual(token, Token(second));
        Assert.Matches(TokenShape(), token);

        await using var db = fixture.CreateDbContext(centre.Entity);
        var links = await db.ReportLinks.AsNoTracking().OrderBy(l => l.Id).ToListAsync();
        Assert.Equal(2, links.Count);
        Assert.Equal(SHA256.HashData(Encoding.ASCII.GetBytes(token)), links[0].TokenHash);
        Assert.Equal((centre.Data.StudentId, new DateOnly(2026, 9, 1), "Link Employee"), (links[0].StudentId, links[0].Month, links[0].CreatedByName));

        var entries = await db.AuditEntries.AsNoTracking()
            .Where(a => a.CentreId == centre.Entity.Id && a.Action == AuditActions.ReportLinkCreated).ToListAsync();
        Assert.Equal(2, entries.Count);
        Assert.Contains("Link Student", entries[0].Details, StringComparison.Ordinal);
        Assert.All(entries, e => Assert.DoesNotContain(token, e.Details + e.EntityRef, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_link_shows_the_guardians_report_and_nothing_else_without_signing_in()
    {
        using var centre = await CentreAsync();
        var token = Token(await SendAsync(centre.Employee, centre.Data.StudentId));
        var printed = await ReadAsync<StudentMonthlyReport>(
            await centre.Manager.GetAsync($"/api/students/{centre.Data.StudentId}/monthly-report?month={Month}"));

        using var guardian = new BrowserSession(fixture.Factory, centre.Host);
        using var response = await guardian.GetAsync($"/api/shared-reports/{token}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertPrivate(response);

        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal(["attendance", "exams", "fullName", "gradeName", "guardianName", "money", "month"], Names(json.RootElement).Order());
        // No id of anything, at any depth.
        Assert.DoesNotContain(AllNames(json.RootElement), name => name.EndsWith("id", StringComparison.OrdinalIgnoreCase));

        var shared = await guardian.GetAsync($"/api/shared-reports/{token}");
        var report = await ReadAsync<SharedReport>(shared);
        Assert.Equal((printed.FullName, printed.GradeName, printed.Month), (report.FullName, report.GradeName, report.Month));
        Assert.Equal(("Link Group", 1, 0, 0), report.Attendance!.Select(a => (a.GroupName, a.Present, a.Absent, a.Excused)).Single());
        Assert.Equal(("Link Group", 25000, 10000, 15000), report.Money!.Lines.Select(l => (l.GroupName, l.NetPiasters, l.PaidPiasters, l.RemainingPiasters)).Single());
        Assert.Null(report.Exams);

        // The link opens nothing else.
        using var student = await guardian.GetAsync($"/api/students/{centre.Data.StudentId}");
        Assert.Equal(HttpStatusCode.Unauthorized, student.StatusCode);
    }

    [Fact]
    public async Task The_page_answers_200_for_a_live_link_and_404_otherwise()
    {
        var root = Directory.CreateTempSubdirectory("educore-shell-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(root.FullName, "index.html"), "<app-root></app-root>");
            using var centre = await CentreAsync();
            var token = Token(await SendAsync(centre.Employee, centre.Data.StudentId));
            await using var site = fixture.Factory.WithWebHostBuilder(web => web.UseWebRoot(root.FullName));
            using var guardian = new BrowserSession(site, centre.Host);

            using var live = await guardian.GetAsync($"/r/{token}");
            Assert.Equal(HttpStatusCode.OK, live.StatusCode);
            Assert.Contains("<app-root>", await live.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            AssertPrivate(live);
            Assert.Equal("text/html", live.Content.Headers.ContentType!.MediaType);
            Assert.True(live.Headers.Contains("Content-Security-Policy"));

            foreach (var unknown in new[] { new string('A', 43), "x" })
            {
                using var missing = await guardian.GetAsync($"/r/{unknown}");
                Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
                Assert.Contains("<app-root>", await missing.Content.ReadAsStringAsync(), StringComparison.Ordinal);
                AssertPrivate(missing);
            }

            // Every other page keeps the site's usual policy.
            using var home = await guardian.GetAsync("/students");
            Assert.Equal("strict-origin-when-cross-origin", Assert.Single(home.Headers.GetValues("Referrer-Policy")));
            Assert.False(home.Headers.Contains("X-Robots-Tag"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_link_ends_after_its_last_day()
    {
        using var centre = await CentreAsync();
        var token = Token(await SendAsync(centre.Employee, centre.Data.StudentId));
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(centre.Host, token));

        await using (var db = fixture.CreateDbContext(centre.Entity))
        {
            await db.ReportLinks.ExecuteUpdateAsync(s => s
                .SetProperty(l => l.CreatedAtUtc, DateTime.UtcNow.AddDays(-31))
                .SetProperty(l => l.ExpiresAtUtc, DateTime.UtcNow.AddMinutes(-1)));
        }

        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(centre.Host, token));
        Assert.Empty(await LinksAsync(centre.Manager, centre.Data.StudentId));
    }

    [Fact]
    public async Task A_manager_stops_a_link_and_the_others_go_on()
    {
        using var centre = await CentreAsync();
        var student = centre.Data.StudentId;
        var stopped = Token(await SendAsync(centre.Employee, student));
        var kept = Token(await SendAsync(centre.Manager, student));

        var links = await LinksAsync(centre.Manager, student);
        // Newest first.
        Assert.Equal(["Link Manager", "Link Employee"], links.Select(l => l.CreatedByName));
        Assert.All(links, l => Assert.Equal(new DateOnly(2026, 9, 1), l.Month));
        var path = $"/api/students/{student}/report-links/{links[1].Id}";

        using (var refused = await centre.Employee.SendAsync(HttpMethod.Delete, path, null))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using (var hidden = await centre.Employee.GetAsync($"/api/students/{student}/report-links"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);
        }

        using (var done = await centre.Manager.SendAsync(HttpMethod.Delete, path, null))
        {
            Assert.Equal(HttpStatusCode.NoContent, done.StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(centre.Host, stopped));
        Assert.Equal(HttpStatusCode.OK, await OpenAsync(centre.Host, kept));
        Assert.Equal([links[0].Id], (await LinksAsync(centre.Manager, student)).Select(l => l.Id));

        // A second press finds nothing left to stop, and writes nothing.
        using (var again = await centre.Manager.SendAsync(HttpMethod.Delete, path, null))
        {
            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        }

        await using var db = fixture.CreateDbContext(centre.Entity);
        var entry = await db.AuditEntries.AsNoTracking()
            .SingleAsync(a => a.CentreId == centre.Entity.Id && a.Action == AuditActions.ReportLinkRevoked);
        Assert.Contains("Link Student", entry.Details, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_link_opens_on_its_own_centres_site_only()
    {
        using var centre = await CentreAsync();
        using var other = await CentreAsync();
        var token = Token(await SendAsync(centre.Employee, centre.Data.StudentId));
        var link = Assert.Single(await LinksAsync(centre.Manager, centre.Data.StudentId));

        Assert.Equal(HttpStatusCode.OK, await OpenAsync(centre.Host, token));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(other.Host, token));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync(ApiFixture.PlatformHost, token));
        Assert.Equal(HttpStatusCode.NotFound, await OpenAsync("nowhere.test", token));

        // Another centre's manager can neither make, see nor stop links for this student.
        using (var made = await other.Manager.PostAsync($"/api/students/{centre.Data.StudentId}/report-links?month={Month}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, made.StatusCode);
        }

        using (var seen = await other.Manager.GetAsync($"/api/students/{centre.Data.StudentId}/report-links"))
        {
            Assert.Equal(HttpStatusCode.NotFound, seen.StatusCode);
        }

        foreach (var student in new[] { centre.Data.StudentId, other.Data.StudentId })
        {
            using var stopped = await other.Manager.SendAsync(HttpMethod.Delete, $"/api/students/{student}/report-links/{link.Id}", null);
            Assert.Equal(HttpStatusCode.NotFound, stopped.StatusCode);
        }

        Assert.Equal(HttpStatusCode.OK, await OpenAsync(centre.Host, token));
    }

    [Fact]
    public async Task A_link_needs_a_real_month_and_a_mobile_and_a_member_of_staff()
    {
        using var centre = await CentreAsync();
        var path = $"/api/students/{centre.Data.StudentId}/report-links";
        foreach (var month in new[] { "2019-12", "2099-01", "nonsense" })
        {
            using var refused = await centre.Employee.PostAsync($"{path}?month={month}");
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        using (var visitor = new BrowserSession(fixture.Factory, centre.Host))
        {
            await visitor.StartAsync();
            using var refused = await visitor.PostAsync($"{path}?month={Month}");
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        await using var db = fixture.CreateDbContext(centre.Entity);
        await db.Students.ExecuteUpdateAsync(s => s.SetProperty(x => x.Phone, "0221234567"));
        using (var refused = await centre.Employee.PostAsync($"{path}?month={Month}"))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("no_mobile", await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.False(await db.ReportLinks.AnyAsync());
    }

    [Fact]
    public async Task Opening_links_is_rate_limited()
    {
        using var centre = await CentreAsync();
        await using var limited = fixture.Factory.WithWebHostBuilder(web => web.UseSetting("Security:SharedReportsPerMinute", "3"));
        using var visitor = new BrowserSession(limited, centre.Host);
        for (var i = 0; i < 3; i++)
        {
            using var missing = await visitor.GetAsync($"/api/shared-reports/{new string((char)('A' + i), 43)}");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        using var api = await visitor.GetAsync($"/api/shared-reports/{new string('D', 43)}");
        Assert.Equal(HttpStatusCode.TooManyRequests, api.StatusCode);
        // The page and its data share one allowance, so neither can be used to guess past it.
        using var page = await visitor.GetAsync($"/r/{new string('D', 43)}");
        Assert.Equal(HttpStatusCode.TooManyRequests, page.StatusCode);
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{42}[A-Za-z0-9]$")]
    private static partial Regex TokenShape();

    private static string Token(ReportLinkMessage message) => message.Url[(message.Url.LastIndexOf('/') + 1)..];

    private static void AssertPrivate(HttpResponseMessage response)
    {
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Equal("noindex, nofollow", Assert.Single(response.Headers.GetValues("X-Robots-Tag")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }

    private static IEnumerable<string> Names(JsonElement element) => element.EnumerateObject().Select(p => p.Name);

    private static IEnumerable<string> AllNames(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(p => AllNames(p.Value).Prepend(p.Name)),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(AllNames),
        _ => [],
    };

    private static async Task<ReportLinkMessage> SendAsync(BrowserSession staff, int student) =>
        await ReadAsync<ReportLinkMessage>(await staff.PostAsync($"/api/students/{student}/report-links?month={Month}"));

    private static async Task<List<ReportLinkView>> LinksAsync(BrowserSession manager, int student) =>
        await ReadAsync<List<ReportLinkView>>(await manager.GetAsync($"/api/students/{student}/report-links"));

    /// <summary>What a visitor who is not signed in gets for the link's report on this host.</summary>
    private async Task<HttpStatusCode> OpenAsync(string host, string token)
    {
        using var visitor = new BrowserSession(fixture.Factory, host);
        using var response = await visitor.GetAsync($"/api/shared-reports/{token}");
        return response.StatusCode;
    }

    private async Task<Centre> CentreAsync()
    {
        var slug = "l" + Guid.NewGuid().ToString("N")[..12];
        var host = slug + ".test";
        int centreId;
        using (var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test"))
        {
            centreId = (await ReadAsync<CentreDetail>(
                await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = host, planId = Plan.FullId }),
                HttpStatusCode.Created)).Id;
        }

        ApplicationUser recorder;
        await using (var scope = fixture.Factory.Services.CreateAsyncScope())
        {
            var accounts = scope.ServiceProvider.GetRequiredService<UserAccountService>();
            recorder = TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Link Manager", $"manager@{host}", null, TestUsers.Password, Roles.Manager)));
            TestUsers.Created(await accounts.CreateCentreUserAsync(
                centreId, new NewUser("Link Employee", null, "01000000008", TestUsers.Password, Roles.Employee)));
        }

        EduCore.Domain.Centres.Centre entity;
        await using (var db = fixture.CreateDbContext())
        {
            entity = await db.Centres.SingleAsync(c => c.Id == centreId);
        }

        var data = await CentreData.SeedAsync(fixture.CreateDbContext(entity), "Link", recorder);
        return new Centre(entity, host, data, await SignInAsync(host, $"manager@{host}"), await SignInAsync(host, "01000000008"));
    }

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
}
