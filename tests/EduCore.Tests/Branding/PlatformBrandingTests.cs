using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using EduCore.Infrastructure.Branding;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Branding;

/// <summary>
/// The platform site's own look: stored apart from every centre's (changing one never changes the
/// other), changed by platform super admins only, and unknown on centre hosts.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class PlatformBrandingTests(ApiFixture fixture)
{
    private const string Path = "/api/platform/branding";

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 9, 8, 7];

    private static readonly string[] TwoDesigns = ["tabler", "sneat"];

    private static readonly string[] OneDesign = ["tabler"];

    private sealed record Look(string? PrimaryColor, string? LogoUrl, BrandingThemeChoice Themes);

    private sealed record CentreInfo(Look Branding);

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

    private async Task<Look> PlatformLookAsync()
    {
        using var visitor = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        return await ReadAsync<Look>(await visitor.GetAsync($"{Path}/view"));
    }

    private async Task<Look> CentreLookAsync(string host)
    {
        using var visitor = new BrowserSession(fixture.Factory, host);
        return (await ReadAsync<CentreInfo>(await visitor.GetAsync("/api/centre"))).Branding;
    }

    private static Task<HttpResponseMessage> SetColourAsync(BrowserSession browser, string path, string? colour) =>
        browser.SendAsync(HttpMethod.Put, path, new { colors = new { primaryColor = colour } });

    [Fact]
    public async Task Platform_and_centre_looks_never_change_each_other()
    {
        using var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test");
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        var centreBefore = await CentreLookAsync("alnoor.test");
        try
        {
            // The platform's colour changes the platform site only.
            var saved = await ReadAsync<BrandingSettings>(await SetColourAsync(admin, Path, "#0e7c66"));
            Assert.Equal("#0e7c66", saved.PrimaryColor);
            Assert.True(saved.AdvancedEnabled);
            Assert.Equal("#0e7c66", (await PlatformLookAsync()).PrimaryColor);
            Assert.Equal(centreBefore.PrimaryColor, (await CentreLookAsync("alnoor.test")).PrimaryColor);
            Assert.Equal(centreBefore.PrimaryColor, (await ReadAsync<BrandingSettings>(await manager.GetAsync("/api/branding"))).PrimaryColor);

            // And a centre's colour changes that centre only.
            await ReadAsync<BrandingSettings>(await SetColourAsync(manager, "/api/branding", "#7a3e9d"));
            Assert.Equal("#7a3e9d", (await CentreLookAsync("alnoor.test")).PrimaryColor);
            Assert.Equal("#0e7c66", (await PlatformLookAsync()).PrimaryColor);

            // Its own default design, independent of any centre's.
            var themed = await ReadAsync<BrandingSettings>(await admin.SendAsync(HttpMethod.Put, Path,
                new { themes = new { allowed = TwoDesigns, @default = "sneat" } }));
            Assert.Equal("sneat", themed.Themes.Default);
            Assert.Equal("sneat", (await PlatformLookAsync()).Themes.Default);
            Assert.NotEqual("sneat", (await CentreLookAsync("alnoor.test")).Themes.Default);

            // The same colour rules as centres.
            using var tooLight = await SetColourAsync(admin, Path, "#ffff00");
            Assert.Equal(HttpStatusCode.BadRequest, tooLight.StatusCode);
        }
        finally
        {
            await ReadAsync<BrandingSettings>(await SetColourAsync(admin, Path, null));
            await ReadAsync<BrandingSettings>(await admin.SendAsync(HttpMethod.Put, Path, new { themes = new { allowed = OneDesign, @default = "tabler" } }));
            await ReadAsync<BrandingSettings>(await SetColourAsync(manager, "/api/branding", centreBefore.PrimaryColor));
        }
    }

    [Fact]
    public async Task Platform_logo_is_served_on_the_platform_host_only()
    {
        using var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test");
        var file = new ByteArrayContent(Png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        using var form = new MultipartFormDataContent { { file, "file", "logo.png" } };
        try
        {
            await ReadAsync<BrandingSettings>(await admin.SendAsync(HttpMethod.Put, $"{Path}/logo", form));
            var look = await PlatformLookAsync();
            Assert.StartsWith($"{Path}/logo?v=", look.LogoUrl, StringComparison.Ordinal);

            using var visitor = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
            using (var served = await visitor.GetAsync(look.LogoUrl!))
            {
                Assert.Equal(HttpStatusCode.OK, served.StatusCode);
                Assert.Equal(Png, await served.Content.ReadAsByteArrayAsync());
            }

            // No centre shows it.
            Assert.Null((await CentreLookAsync("alnoor.test")).LogoUrl);
        }
        finally
        {
            using var removed = await admin.SendAsync(HttpMethod.Delete, $"{Path}/logo", null);
            Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        }
    }

    [Fact]
    public async Task Operators_cannot_change_it()
    {
        using var operatorSession = await SignInAsync(ApiFixture.PlatformHost, "operator@platform.test");
        using (var read = await operatorSession.GetAsync(Path))
        {
            Assert.Equal(HttpStatusCode.Forbidden, read.StatusCode);
        }

        using (var write = await SetColourAsync(operatorSession, Path, "#0e7c66"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        }

        // They still manage centres.
        using (var centres = await operatorSession.GetAsync("/api/platform/centres"))
        {
            Assert.Equal(HttpStatusCode.OK, centres.StatusCode);
        }

        // Their session says what they are, for the disabled menu entry.
        var me = await ReadAsync<Me>(await operatorSession.GetAsync("/api/auth/me"));
        Assert.DoesNotContain("PlatformSuperAdmin", me.Roles);
        using var admin = await SignInAsync(ApiFixture.PlatformHost, "admin@platform.test");
        Assert.Contains("PlatformSuperAdmin", (await ReadAsync<Me>(await admin.GetAsync("/api/auth/me"))).Roles);
    }

    private sealed record Me(string[] Roles);

    [Theory]
    [InlineData("/api/platform/branding")]
    [InlineData("/api/platform/branding/view")]
    [InlineData("/api/platform/branding/logo")]
    public async Task Centre_hosts_do_not_know_it(string path)
    {
        using var manager = await SignInAsync("alnoor.test", "manager@alnoor.test");
        using (var read = await manager.GetAsync(path))
        {
            Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        }

        using var write = await SetColourAsync(manager, "/api/platform/branding", "#0e7c66");
        Assert.Equal(HttpStatusCode.NotFound, write.StatusCode);
    }
}
