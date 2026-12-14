using System.Net;
using System.Net.Http.Json;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Academics;

/// <summary>
/// Possible duplicates shown before a new student is saved: same name (spelling variants and
/// spaces ignored) or same own phone; never a guardian's phone, never another centre's students.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class SimilarStudentsTests(ApiFixture fixture)
{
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

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static string Phone() => "010" + Random.Shared.Next(10_000_000, 99_999_999);

    private static Task<HttpResponseMessage> SimilarAsync(BrowserSession session, string? fullName, string? phone)
    {
        var query = new List<string>();
        if (fullName is not null)
        {
            query.Add("fullName=" + Uri.EscapeDataString(fullName));
        }

        if (phone is not null)
        {
            query.Add("phone=" + Uri.EscapeDataString(phone));
        }

        return session.GetAsync("/api/students/similar" + (query.Count == 0 ? "" : "?" + string.Join('&', query)));
    }

    private async Task<StudentView> AddAsync(BrowserSession session, string fullName, string? phone = null, string? guardianPhone = null) =>
        await ReadAsync<StudentView>(
            await session.PostAsync("/api/students", new { fullName, phone, guardianPhone, gradeId = fixture.Alnoor.GradeId }),
            HttpStatusCode.Created);

    [Fact]
    public async Task The_same_name_is_found_whatever_the_spelling_of_alef_taa_yaa_and_spaces()
    {
        using var employee = await SignInAsync("alnoor.test", "01000000002");
        var tag = Tag();
        var stored = await AddAsync(employee, $"أحمد على  {tag}");
        var hamza = await AddAsync(employee, $"إسلام فاطمة {tag}");

        var found = await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, $"احمد علي{tag}", null));
        var match = Assert.Single(found);
        Assert.Equal((stored.Id, true, false, "أحمد على " + tag), (match.Id, match.SameName, match.SamePhone, match.FullName));
        Assert.Equal(stored.GradeName, match.GradeName);

        found = await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, $"  آسلام فاطمه   {tag} ", null));
        Assert.Equal([hamza.Id], found.Select(s => s.Id));

        // With a phone that is not the student's, it is a name match only.
        match = Assert.Single(await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, $"احمد علي{tag}", Phone())));
        Assert.Equal((stored.Id, true, false), (match.Id, match.SameName, match.SamePhone));

        // A different name is not a match.
        Assert.Empty(await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, $"أحمد {tag}", null)));
    }

    [Fact]
    public async Task Tashkeel_tatweel_and_letter_case_do_not_hide_the_same_name()
    {
        using var employee = await SignInAsync("alnoor.test", "01000000002");
        var tag = Tag();
        var marked = await AddAsync(employee, $"مُحَمَّدٌ عـــلِيّ {tag}");
        var plain = await AddAsync(employee, $"يوسف كريم {tag}");
        var latin = await AddAsync(employee, $"Omar Hany {tag}");

        var match = Assert.Single(await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, $"محمد علي {tag}", null)));
        Assert.Equal((marked.Id, true), (match.Id, match.SameName));
        match = Assert.Single(await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, $"يُوسُفْ كـريـم {tag}", null)));
        Assert.Equal((plain.Id, true), (match.Id, match.SameName));
        match = Assert.Single(await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, $"OMAR hany {tag}", null)));
        Assert.Equal((latin.Id, true), (match.Id, match.SameName));

        // Marks alone are not a name, and a name differing in more than marks is not a match.
        Assert.Empty(await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, "ـــَُ", null)));
        Assert.Empty(await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, $"محمود علي {tag}", null)));
    }

    [Fact]
    public async Task The_same_own_phone_is_found_but_not_a_shared_guardian_phone()
    {
        using var employee = await SignInAsync("alnoor.test", "01000000002");
        var phone = Phone();
        var guardian = Phone();
        var own = await AddAsync(employee, "Phone Owner " + Tag(), phone);
        await AddAsync(employee, "Sibling " + Tag(), guardianPhone: guardian);

        var found = await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, "Someone Else " + Tag(), "+2" + phone));
        var match = Assert.Single(found);
        Assert.Equal((own.Id, false, true), (match.Id, match.SameName, match.SamePhone));

        Assert.Empty(await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, null, guardian)));
        // Nothing to compare.
        Assert.Empty(await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, " ", "abc")));
        Assert.Empty(await ReadAsync<SimilarStudent[]>(await SimilarAsync(employee, null, null)));
    }

    [Fact]
    public async Task Archived_students_come_after_active_ones_and_at_most_five_are_shown()
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        var tag = Tag();
        var phone = Phone();
        var archived = await AddAsync(manager, $"Twin {tag}");
        await ReadAsync<StudentView>(await manager.PostAsync($"/api/students/{archived.Id}/archive"));
        var active = new List<int>();
        for (var i = 0; i < 5; i++)
        {
            active.Add((await AddAsync(manager, i == 0 ? $"Twin {tag}" : $"Other {i} {tag}", phone)).Id);
        }

        var found = await ReadAsync<SimilarStudent[]>(await SimilarAsync(manager, $"twin {tag}", phone));
        Assert.Equal(SimilarStudentsLimit, found.Length);
        Assert.All(found, s => Assert.True(s.IsActive));
        Assert.Equal((true, true), (found.Single(s => s.Id == active[0]).SameName, found.Single(s => s.Id == active[0]).SamePhone));

        found = await ReadAsync<SimilarStudent[]>(await SimilarAsync(manager, $"twin {tag}", null));
        Assert.Equal([active[0], archived.Id], found.Select(s => s.Id));
        Assert.False(found[1].IsActive);
    }

    private const int SimilarStudentsLimit = StudentService.MaxSimilar;

    [Fact]
    public async Task Another_centres_students_are_never_shown()
    {
        using var alnoor = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using var mostakbal = await SignInAsync("mostakbal.test", "manager@mostakbal.test");
        var tag = Tag();
        var phone = Phone();
        await AddAsync(alnoor, $"Secret {tag}", phone);

        Assert.Empty(await ReadAsync<SimilarStudent[]>(await SimilarAsync(mostakbal, $"Secret {tag}", phone)));
    }

    [Fact]
    public async Task Signed_out_visitors_cannot_look()
    {
        using var visitor = new BrowserSession(fixture.Factory, "alnoor.test");
        using var response = await SimilarAsync(visitor, "x", null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
