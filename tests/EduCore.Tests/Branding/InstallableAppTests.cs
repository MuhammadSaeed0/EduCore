using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Api.Branding;
using EduCore.Domain.Branding;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Branding;
using EduCore.Infrastructure.Platform;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Branding;

/// <summary>
/// What a phone needs to install the site: a manifest and icons in the look of the site it is on.
/// The centre comes from the host only, and nothing in them is private.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class InstallableAppTests(ApiFixture fixture)
{
    private const string PlatformBranding = "/api/platform/branding";

    private sealed record Centre(int Id, string Host, BrowserSession Manager) : IDisposable
    {
        public void Dispose() => Manager.Dispose();
    }

    private async Task<BrowserSession> AdminAsync(string login = "admin@platform.test")
    {
        var browser = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync(login, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    private async Task<Centre> CentreAsync(string name)
    {
        using var admin = await AdminAsync();
        var slug = "p" + Guid.NewGuid().ToString("N")[..12];
        var detail = await ReadAsync<CentreDetail>(
            await admin.PostAsync("/api/platform/centres", new { slug, name, hostName = slug + ".test", planId = Plan.StandardId }),
            HttpStatusCode.Created);
        var email = $"manager@{slug}.test";
        await ReadAsync<ManagerView>(
            await admin.PostAsync($"/api/platform/centres/{detail.Id}/managers", new { fullName = "App Manager", email, password = TestUsers.Password }),
            HttpStatusCode.Created);
        await fixture.KeepPasswordsAsync(slug + ".test");
        var manager = new BrowserSession(fixture.Factory, slug + ".test");
        using var login = await manager.LoginAsync(email, TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return new Centre(detail.Id, slug + ".test", manager);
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
            return json.RootElement.GetProperty("errors").GetProperty(field).EnumerateArray().Select(c => c.GetString()!).ToArray();
        }
    }

    /// <summary>The start of a PNG of the given size: what the server reads to check it.</summary>
    private static byte[] Png(int width, int? height = null, byte mark = 0, int length = 64)
    {
        var data = new byte[length];
        ((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13]).CopyTo(data);
        "IHDR"u8.CopyTo(data.AsSpan(12));
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(16), width);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(20), height ?? width);
        data[^1] = mark;
        return data;
    }

    private static MultipartFormDataContent Form(params (string Name, byte[] Data)[] files)
    {
        var form = new MultipartFormDataContent { { new StringContent("x"), "other" } };
        foreach (var (name, data) in files)
        {
            var file = new ByteArrayContent(data);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            form.Add(file, name, name + ".png");
        }

        return form;
    }

    private static MultipartFormDataContent Icons(byte mark = 0) =>
        Form(("icon180", Png(180, mark: mark)), ("icon192", Png(192, mark: mark)), ("icon512", Png(512, mark: mark)));

    private static async Task<int> SetLogoAsync(BrowserSession browser, string path = "/api/branding") =>
        (await ReadAsync<BrandingSettings>(await browser.SendAsync(HttpMethod.Put, path + "/logo", Form(("file", Png(300, 80)))))).Effective.LogoVersion!.Value;

    private async Task<JsonElement> ManifestAsync(string host)
    {
        using var visitor = new BrowserSession(fixture.Factory, host);
        using var response = await visitor.GetAsync("/manifest.webmanifest");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/manifest+json", response.Content.Headers.ContentType!.MediaType);
        Assert.True(response.Headers.CacheControl!.NoCache);
        return JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
    }

    private static string[] IconUrls(JsonElement manifest) =>
        manifest.GetProperty("icons").EnumerateArray().Select(i => i.GetProperty("src").GetString()!).Distinct().ToArray();

    [Fact]
    public async Task A_centre_without_a_logo_installs_under_its_name_with_its_letter()
    {
        using var centre = await CentreAsync("سنتر النور التعليمي");
        await ReadAsync<BrandingSettings>(await centre.Manager.SendAsync(HttpMethod.Put, "/api/branding", new { colors = new { primaryColor = "#0e7c66" } }));

        var manifest = await ManifestAsync(centre.Host);
        Assert.Equal("سنتر النور التعليمي", manifest.GetProperty("name").GetString());
        Assert.Equal("سنتر النور", manifest.GetProperty("short_name").GetString());
        Assert.Equal(("ar", "rtl"), (manifest.GetProperty("lang").GetString(), manifest.GetProperty("dir").GetString()));
        Assert.Equal(("/", "/", "standalone"),
            (manifest.GetProperty("start_url").GetString(), manifest.GetProperty("scope").GetString(), manifest.GetProperty("display").GetString()));
        Assert.Equal("#0e7c66", manifest.GetProperty("theme_color").GetString());
        var url = Assert.Single(IconUrls(manifest));
        Assert.Equal(["any", "maskable"], manifest.GetProperty("icons").EnumerateArray().Select(i => i.GetProperty("purpose").GetString()));

        using var visitor = new BrowserSession(fixture.Factory, centre.Host);
        using var icon = await visitor.GetAsync(url);
        Assert.Equal("image/svg+xml", icon.Content.Headers.ContentType!.MediaType);
        Assert.Contains("sandbox", icon.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
        var svg = await icon.Content.ReadAsStringAsync();
        Assert.Contains("#0e7c66", svg, StringComparison.Ordinal);
        Assert.Contains(">ن<", svg, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_logos_icons_replace_the_letter_until_the_logo_changes()
    {
        using var centre = await CentreAsync("Icons Centre");
        var version = await SetLogoAsync(centre.Manager);
        Assert.False((await ReadAsync<BrandingSettings>(await centre.Manager.GetAsync("/api/branding"))).HasAppIcons);

        var saved = await ReadAsync<BrandingSettings>(await centre.Manager.SendAsync(HttpMethod.Put, $"/api/branding/app-icons?v={version}", Icons(mark: 7)));
        Assert.True(saved.HasAppIcons);
        // Sent twice (two tabs open): the same icons, no error.
        await ReadAsync<BrandingSettings>(await centre.Manager.SendAsync(HttpMethod.Put, $"/api/branding/app-icons?v={version}", Icons(mark: 7)));

        var manifest = await ManifestAsync(centre.Host);
        Assert.Equal([$"/app-icons/192.png?v={version}", $"/app-icons/512.png?v={version}"], IconUrls(manifest));
        Assert.Equal(4, manifest.GetProperty("icons").GetArrayLength());

        using var visitor = new BrowserSession(fixture.Factory, centre.Host);
        foreach (var size in new[] { 180, 192, 512 })
        {
            using var icon = await visitor.GetAsync($"/app-icons/{size}.png?v={version}");
            Assert.Equal(HttpStatusCode.OK, icon.StatusCode);
            Assert.Equal("image/png", icon.Content.Headers.ContentType!.MediaType);
            Assert.Equal(Png(size, mark: 7), await icon.Content.ReadAsByteArrayAsync());
            Assert.Equal(TimeSpan.FromDays(365), icon.Headers.CacheControl!.MaxAge);
        }

        // Without a version (the phone's home-screen icon) it is checked again each time.
        using (var plain = await visitor.GetAsync("/app-icons/180.png"))
        {
            Assert.True(plain.Headers.CacheControl!.NoCache);
        }

        // Another centre keeps its own.
        Assert.DoesNotContain(IconUrls(await ManifestAsync("alnoor.test")), u => u.Contains(".png", StringComparison.Ordinal));

        // A new logo drops the icons of the old one, and so does removing it.
        var next = await SetLogoAsync(centre.Manager);
        Assert.False((await ReadAsync<BrandingSettings>(await centre.Manager.GetAsync("/api/branding"))).HasAppIcons);
        Assert.StartsWith("/app-icons/letter.svg", Assert.Single(IconUrls(await ManifestAsync(centre.Host))), StringComparison.Ordinal);
        await ReadAsync<BrandingSettings>(await centre.Manager.SendAsync(HttpMethod.Put, $"/api/branding/app-icons?v={next}", Icons()));
        Assert.False((await ReadAsync<BrandingSettings>(await centre.Manager.SendAsync(HttpMethod.Delete, "/api/branding/logo", null))).HasAppIcons);
        using var gone = await visitor.GetAsync($"/app-icons/512.png?v={next}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);

        // Browsers keep pictures by address for a year, so a later logo never gets an old one.
        // (Versions after a removal count seconds; a person takes longer than this test to pick a file.)
        await Task.Delay(TimeSpan.FromSeconds(2.1));
        Assert.True(await SetLogoAsync(centre.Manager) > next);
    }

    [Fact]
    public async Task Icons_are_checked_by_content_and_size_and_against_the_current_logo()
    {
        using var centre = await CentreAsync("Checked Icons");
        Task<HttpResponseMessage> Put(int version, MultipartFormDataContent form) =>
            centre.Manager.SendAsync(HttpMethod.Put, $"/api/branding/app-icons?v={version}", form);

        // No logo yet, so nothing to draw them from.
        Assert.Equal(["busy"], await ErrorsAsync(await Put(1, Icons()), "logo", HttpStatusCode.Conflict));

        var version = await SetLogoAsync(centre.Manager);
        Assert.Equal(["busy"], await ErrorsAsync(await Put(version + 1, Icons()), "logo", HttpStatusCode.Conflict));

        var (i180, i192, i512) = (("icon180", Png(180)), ("icon192", Png(192)), ("icon512", Png(512)));
        Assert.Equal(["required"], await ErrorsAsync(await Put(version, Form(i180, i192)), "icon512"));
        Assert.Equal(["invalid_image"], await ErrorsAsync(await Put(version, Form(i180, i192, ("icon512", Png(192)))), "icon512"));
        Assert.Equal(["invalid_image"], await ErrorsAsync(await Put(version, Form(i180, ("icon192", Png(192, 100)), i512)), "icon192"));
        Assert.Equal(["invalid_image"], await ErrorsAsync(await Put(version, Form(("icon180", "<svg/>"u8.ToArray()), i192, i512)), "icon180"));
        Assert.Equal(["too_large"], await ErrorsAsync(
            await Put(version, Form(i180, i192, ("icon512", Png(512, length: BrandingImage.AppIconMaxBytes + 1)))), "icon512"));
        Assert.False((await ReadAsync<BrandingSettings>(await centre.Manager.GetAsync("/api/branding"))).HasAppIcons);
    }

    [Fact]
    public async Task Only_those_who_change_the_look_send_icons()
    {
        using var centre = await CentreAsync("Guarded Icons");
        var version = await SetLogoAsync(centre.Manager);
        using (var visitor = new BrowserSession(fixture.Factory, centre.Host))
        using (var refused = await visitor.SendAsync(HttpMethod.Put, $"/api/branding/app-icons?v={version}", Icons()))
        {
            Assert.NotEqual(HttpStatusCode.OK, refused.StatusCode);
        }

        // The platform draws them for a centre too.
        using var admin = await AdminAsync();
        var saved = await ReadAsync<BrandingSettings>(await admin.SendAsync(HttpMethod.Put, $"/api/platform/centres/{centre.Id}/branding/app-icons?v={version}", Icons()));
        Assert.True(saved.HasAppIcons);
        Assert.Equal(2, IconUrls(await ManifestAsync(centre.Host)).Length);
    }

    [Fact]
    public async Task The_platform_site_installs_under_its_own_name_and_icons()
    {
        var manifest = await ManifestAsync(ApiFixture.PlatformHost);
        Assert.Equal("إدارة المنصة", manifest.GetProperty("name").GetString());

        using (var operatorSession = await AdminAsync("operator@platform.test"))
        using (var refused = await operatorSession.SendAsync(HttpMethod.Put, $"{PlatformBranding}/app-icons?v=1", Icons()))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var admin = await AdminAsync();
        try
        {
            var version = await SetLogoAsync(admin, PlatformBranding);
            Assert.True((await ReadAsync<BrandingSettings>(await admin.SendAsync(HttpMethod.Put, $"{PlatformBranding}/app-icons?v={version}", Icons(mark: 9)))).HasAppIcons);
            using var visitor = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
            using var icon = await visitor.GetAsync($"/app-icons/512.png?v={version}");
            Assert.Equal(Png(512, mark: 9), await icon.Content.ReadAsByteArrayAsync());
        }
        finally
        {
            using var removed = await admin.SendAsync(HttpMethod.Delete, $"{PlatformBranding}/logo", null);
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        }
    }

    [Theory]
    [InlineData("/manifest.webmanifest")]
    [InlineData("/app-icons/letter.svg")]
    [InlineData("/app-icons/180.png")]
    public async Task An_unknown_host_gets_none(string path)
    {
        using var visitor = new BrowserSession(fixture.Factory, "nobody.test");
        using var response = await visitor.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("سنتر النور", "ن")]
    [InlineData("النور", "ن")]
    [InlineData("الف", "ا")]
    [InlineData("مركز", "م")]
    [InlineData("bright academy", "B")]
    [InlineData("  ", "")]
    public void The_letter_is_the_one_the_site_shows(string name, string letter) =>
        Assert.Equal(letter, AppManifest.Initial(name));

    [Theory]
    [InlineData("النور", "النور")]
    [InlineData("Bright Future Academy", "Bright")]
    [InlineData("Internationally Known", "Internationally")]
    [InlineData("A B C D E F G H I", "A B C D E F")]
    public void The_short_name_is_the_words_that_fit_under_an_icon(string name, string expected) =>
        Assert.Equal(expected, AppManifest.ShortName(name));

    [Fact]
    public void A_name_that_looks_like_markup_stays_text() =>
        Assert.Contains("&lt;", AppManifest.LetterIcon("<b", "#1f5fae", "#ffffff"), StringComparison.Ordinal);
}
