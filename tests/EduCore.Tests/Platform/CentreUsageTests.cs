using System.Net;
using System.Net.Http.Json;
using EduCore.Domain.Academics;
using EduCore.Domain.Auditing;
using EduCore.Domain.Plans;
using EduCore.Domain.Students;
using EduCore.Infrastructure.Limits;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Tests.Platform;

/// <summary>
/// The platform's list of centres shows, per centre, what it uses of each limit, its limits and
/// its own latest action. Read on the platform host (no centre resolved), the figures of two
/// centres never mix, and they are the same as each centre's limits tab.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class CentreUsageTests(ApiFixture fixture)
{
    private const string Centres = "/api/platform/centres";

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

    private static async Task<CentreDetail> CreateCentreAsync(BrowserSession admin)
    {
        var slug = "u" + Guid.NewGuid().ToString("N")[..12];
        return await ReadAsync<CentreDetail>(
            await admin.PostAsync(Centres, new { slug, name = "Usage " + slug, hostName = slug + ".test", planId = Plan.BasicId }),
            HttpStatusCode.Created);
    }

    /// <summary>Students, teachers and groups written in a context bound to the centre.</summary>
    private async Task SeedAsync(int centreId, int activeStudents, int inactiveStudents, int teachers, int activeGroups, int inactiveGroups)
    {
        Domain.Centres.Centre centre;
        await using (var global = fixture.CreateDbContext())
        {
            centre = await global.Centres.AsNoTracking().SingleAsync(c => c.Id == centreId);
        }

        await using var db = fixture.CreateDbContext(centre);
        var grade = await db.Grades.OrderBy(g => g.SortOrder).FirstAsync();
        var subject = await db.Subjects.OrderBy(s => s.Name).FirstAsync();
        var staff = Enumerable.Range(1, teachers).Select(i => new Teacher { FullName = $"Usage Teacher {i}" }).ToList();
        db.Teachers.AddRange(staff);
        for (var i = 0; i < activeStudents + inactiveStudents; i++)
        {
            db.Students.Add(new Student { FullName = $"Usage Student {i}", Grade = grade, JoinedOn = new DateOnly(2026, 9, 1), IsActive = i < activeStudents });
        }

        for (var i = 0; i < activeGroups + inactiveGroups; i++)
        {
            db.Groups.Add(new Group
            {
                Name = $"Usage Group {i}", Subject = subject, Grade = grade, Teacher = staff[0], MonthlyFeePiasters = 10000, IsActive = i < activeGroups,
            });
        }

        await db.SaveChangesAsync();
    }

    private static async Task SetLimitsAsync(BrowserSession admin, int centreId, params object[] limits) =>
        await ReadAsync<List<LimitState>>(await admin.SendAsync(HttpMethod.Put, $"{Centres}/{centreId}/limits", new { limits }));

    private async Task<AuditEntry> AuditAsync(int centreId, bool byPlatform)
    {
        await using var db = fixture.CreateDbContext();
        var entry = new AuditEntry { CentreId = centreId, ActorName = "Usage", Action = "usage.test", EntityType = "test", ByPlatform = byPlatform };
        db.AuditEntries.Add(entry);
        await db.SaveChangesAsync();
        return entry;
    }

    private static int Used(CentreSummary centre, string key) => Assert.Single(centre.Limits, l => l.Key == key).Usage;

    private static int? Cap(CentreSummary centre, string key) => Assert.Single(centre.Limits, l => l.Key == key).Value;

    [Fact]
    public async Task Each_centre_shows_its_own_usage_limits_and_latest_action()
    {
        using var admin = await AdminAsync();
        var first = await CreateCentreAsync(admin);
        var second = await CreateCentreAsync(admin);
        await SeedAsync(first.Id, activeStudents: 3, inactiveStudents: 1, teachers: 1, activeGroups: 2, inactiveGroups: 1);
        await SeedAsync(second.Id, activeStudents: 1, inactiveStudents: 0, teachers: 2, activeGroups: 1, inactiveGroups: 0);
        await ReadAsync<ManagerView>(
            await admin.PostAsync($"{Centres}/{first.Id}/managers",
                new { fullName = "Usage Manager", email = $"manager@{first.Slug}.test", password = TestUsers.Password }),
            HttpStatusCode.Created);
        await SetLimitsAsync(admin, first.Id,
            new { key = LimitKeys.Students, value = 3, isUnlimited = false },
            new { key = LimitKeys.Groups, value = 10, isUnlimited = false });
        await SetLimitsAsync(admin, second.Id, new { key = LimitKeys.Students, value = 50, isUnlimited = false });
        var own = await AuditAsync(first.Id, byPlatform: false);
        // Platform actions on a centre (creating it, its limits, this one) are not its own activity.
        await AuditAsync(second.Id, byPlatform: true);

        var list = await ReadAsync<List<CentreSummary>>(await admin.GetAsync(Centres));
        var a = Assert.Single(list, c => c.Id == first.Id);
        var b = Assert.Single(list, c => c.Id == second.Id);

        Assert.Equal(LimitKeys.All.Select(d => d.Key), a.Limits.Select(l => l.Key));
        Assert.Equal((3, 3), (Used(a, LimitKeys.Students), Cap(a, LimitKeys.Students)!.Value));
        Assert.Equal((2, 10), (Used(a, LimitKeys.Groups), Cap(a, LimitKeys.Groups)!.Value));
        Assert.Equal(1, Used(a, LimitKeys.Teachers));
        Assert.Equal(1, Used(a, LimitKeys.Staff));
        Assert.Equal(3, Cap(a, LimitKeys.Staff));
        Assert.NotNull(a.LastActivityUtc);
        // Audit times are kept to the second.
        Assert.Equal(own.CreatedAtUtc, a.LastActivityUtc!.Value, TimeSpan.FromSeconds(1));

        Assert.Equal((1, 50), (Used(b, LimitKeys.Students), Cap(b, LimitKeys.Students)!.Value));
        Assert.Equal(1, Used(b, LimitKeys.Groups));
        Assert.Null(Cap(b, LimitKeys.Groups));
        Assert.Equal(2, Used(b, LimitKeys.Teachers));
        Assert.Equal(0, Used(b, LimitKeys.Staff));
        Assert.Null(b.LastActivityUtc);

        // The same figures as each centre's limits tab, limit by limit.
        foreach (var centre in new[] { a, b })
        {
            var tab = await ReadAsync<List<LimitState>>(await admin.GetAsync($"{Centres}/{centre.Id}/limits"));
            Assert.Equal(
                tab.Select(l => (l.Key, l.Usage, l.IsUnlimited ? null : l.Value)),
                centre.Limits.Select(l => (l.Key, l.Usage, l.Value)));
        }

        // The seeded centres still count their own records only.
        var alnoor = Assert.Single(list, c => c.Slug == "alnoor");
        await using var db = fixture.CreateDbContext(fixture.Centres.Alnoor);
        Assert.Equal(await db.Students.CountAsync(s => s.IsActive), Used(alnoor, LimitKeys.Students));
    }

    [Fact]
    public async Task Only_platform_admins_see_the_list()
    {
        using var manager = new BrowserSession(fixture.Factory, "alnoor.test");
        using (var login = await manager.LoginAsync("manager@alnoor.test", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using (var refused = await manager.GetAsync(Centres))
        {
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        }

        using var anonymous = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var unsigned = await anonymous.GetAsync(Centres);
        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);
    }
}
