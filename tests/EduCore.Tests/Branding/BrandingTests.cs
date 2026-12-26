using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using EduCore.Domain.Branding;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Branding;
using EduCore.Infrastructure.Platform;
using EduCore.Infrastructure.Students;
using EduCore.Tests.Infrastructure;

namespace EduCore.Tests.Branding;

/// <summary>
/// A centre's look: managers and platform admins set the colour, layout, pictures and receipt
/// footer; every visitor of the centre's domains gets the effective look from /api/centre.
/// Each test creates its own centre, so the shared ones keep the default look.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class BrandingTests(ApiFixture fixture)
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 5, 6, 7];

    private sealed record CentreLook(string Name, string? Phone, string? Address, CentreBrandingLook Branding);

    private sealed record CentreBrandingLook(
        string? PrimaryColor,
        string? PrimaryText,
        string? PrimaryDark,
        string? PrimaryDarkText,
        BrandingLayout Layout,
        BrandingDensity Density,
        LoginStyle LoginStyle,
        string? LogoUrl,
        string? LoginImageUrl,
        string? ReceiptFooter);

    private sealed record Centre(int Id, string Host, BrowserSession Manager);

    private async Task<BrowserSession> AdminAsync()
    {
        var browser = new BrowserSession(fixture.Factory, ApiFixture.PlatformHost);
        using var response = await browser.LoginAsync("admin@platform.test", TestUsers.Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    /// <summary>A new centre on the given plan, with a signed-in manager.</summary>
    private async Task<Centre> CentreAsync(BrowserSession admin, int planId = Plan.StandardId, bool advanced = false)
    {
        var slug = "b" + Guid.NewGuid().ToString("N")[..12];
        var detail = await ReadAsync<CentreDetail>(
            await admin.PostAsync("/api/platform/centres", new { slug, name = "Centre " + slug, hostName = slug + ".test", planId, phone = "01012345678", address = "12 Nile St" }),
            HttpStatusCode.Created);
        var email = $"manager@{slug}.test";
        await ReadAsync<ManagerView>(
            await admin.PostAsync($"/api/platform/centres/{detail.Id}/managers", new { fullName = "Look Manager", email, password = TestUsers.Password }),
            HttpStatusCode.Created);

        await fixture.KeepPasswordsAsync(slug + ".test");
        var manager = new BrowserSession(fixture.Factory, slug + ".test");
        using (var login = await manager.LoginAsync(email, TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        if (advanced)
        {
            using var on = await manager.SendAsync(HttpMethod.Put, "/api/features/advanced_branding", new { enabled = true });
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }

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
            return json.RootElement.GetProperty("errors").TryGetProperty(field, out var codes)
                ? codes.EnumerateArray().Select(c => c.GetString()!).ToArray()
                : [];
        }
    }

    private async Task<CentreBrandingLook> LookAsync(string host)
    {
        using var visitor = new BrowserSession(fixture.Factory, host);
        return (await ReadAsync<CentreLook>(await visitor.GetAsync("/api/centre"))).Branding;
    }

    private static MultipartFormDataContent File(byte[] data, string contentType = "image/png", string name = "logo.png")
    {
        var file = new ByteArrayContent(data);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", name } };
    }

    private static object Look(
        string? primaryColor = null,
        int layout = 1,
        int density = 1,
        int loginStyle = 1,
        string? receiptFooter = null) =>
        new
        {
            general = new { layout, loginStyle, receiptFooter },
            colors = new { primaryColor },
            shape = new { density },
        };

    // ---- Colour, density, footer ------------------------------------------------------------

    [Fact]
    public async Task A_new_centre_has_the_default_look()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;

        using (var visitor = new BrowserSession(fixture.Factory, centre.Host))
        {
            var info = await ReadAsync<CentreLook>(await visitor.GetAsync("/api/centre"));
            Assert.Equal("Centre " + centre.Host[..^5], info.Name);
            Assert.Equal("01012345678", info.Phone);
            Assert.Equal("12 Nile St", info.Address);
        }

        var look = await LookAsync(centre.Host);
        Assert.Equal(new CentreBrandingLook(null, null, null, null, BrandingLayout.Sidebar, BrandingDensity.Comfortable, LoginStyle.Plain, null, null, null), look);
    }

    [Fact]
    public async Task A_manager_sets_the_colour_density_and_footer_and_every_visitor_gets_them()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;

        var saved = await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            Look(primaryColor: " #0E7C66 ", density: 2, loginStyle: 2, receiptFooter: " شكراً لثقتكم ")));
        Assert.Equal("#0e7c66", saved.PrimaryColor);
        Assert.Equal("شكراً لثقتكم", saved.ReceiptFooter);

        var look = await LookAsync(centre.Host);
        Assert.Equal("#0e7c66", look.PrimaryColor);
        Assert.Equal("#ffffff", look.PrimaryText);
        Assert.NotNull(look.PrimaryDark);
        Assert.True(BrandingColors.Contrast(look.PrimaryDark, BrandingColors.DarkSurface) >= 4.5);
        Assert.Equal(BrandingDensity.Compact, look.Density);
        Assert.Equal(LoginStyle.Accent, look.LoginStyle);
        Assert.Equal("شكراً لثقتكم", look.ReceiptFooter);

        // Empty colour goes back to the default one.
        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding", Look(primaryColor: "")));
        Assert.Null((await LookAsync(centre.Host)).PrimaryColor);
    }

    [Theory]
    [InlineData("primaryColor", "red", "invalid_color")]
    [InlineData("primaryColor", "#12345", "invalid_color")]
    [InlineData("primaryColor", "#ffff00", "low_contrast")]
    [InlineData("layout", "9", "out_of_range")]
    [InlineData("density", "0", "out_of_range")]
    [InlineData("loginStyle", "7", "out_of_range")]
    public async Task Invalid_choices_are_refused(string field, string value, string code)
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;

        var number = field == "primaryColor" ? 0 : int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        object body = field switch
        {
            "primaryColor" => Look(primaryColor: value),
            "density" => new { shape = new { density = number } },
            _ => new { general = new Dictionary<string, object> { [field] = number } },
        };
        Assert.Equal([code], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding", body), field));

        Assert.Equal(["too_long"], await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, "/api/branding", Look(receiptFooter: new string('x', 151))), "receiptFooter"));
    }

    // ---- Pictures -------------------------------------------------------------------------

    [Fact]
    public async Task A_logo_is_checked_by_content_and_served_safely_under_a_versioned_url()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;

        // Declared as SVG but really a PNG: stored and served as PNG.
        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding/logo", File(Png, "image/svg+xml", "logo.svg")));
        var look = await LookAsync(centre.Host);
        Assert.StartsWith("/api/centre/logo?v=", look.LogoUrl, StringComparison.Ordinal);

        using var visitor = new BrowserSession(fixture.Factory, centre.Host);
        using (var served = await visitor.GetAsync(look.LogoUrl!))
        {
            Assert.Equal(HttpStatusCode.OK, served.StatusCode);
            Assert.Equal("image/png", served.Content.Headers.ContentType!.MediaType);
            Assert.Equal(Png, await served.Content.ReadAsByteArrayAsync());
            Assert.Equal("nosniff", served.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Contains("sandbox", served.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);
            Assert.True(served.Headers.CacheControl!.Public);
            Assert.Equal(TimeSpan.FromDays(365), served.Headers.CacheControl.MaxAge);
        }

        using (var unversioned = await visitor.GetAsync("/api/centre/logo"))
        {
            Assert.True(unversioned.Headers.CacheControl!.NoCache);
        }

        var second = await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding/logo", File(Jpeg, "image/jpeg", "logo.jpg")));
        var secondUrl = $"/api/centre/logo?v={second.Effective.LogoVersion}";
        Assert.NotEqual(look.LogoUrl, secondUrl);
        Assert.Equal(secondUrl, (await LookAsync(centre.Host)).LogoUrl);

        var removed = await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Delete, "/api/branding/logo", null));
        Assert.False(removed.HasLogo);
        Assert.Null((await LookAsync(centre.Host)).LogoUrl);
        using var gone = await visitor.GetAsync(secondUrl);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task Pictures_that_are_not_png_jpeg_or_webp_or_too_large_are_refused()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;

        var svg = "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"u8.ToArray();
        Assert.Equal(["invalid_image"], await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, "/api/branding/logo", File(svg, "image/svg+xml", "logo.svg")), "file"));
        Assert.Equal(["invalid_image"], await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, "/api/branding/logo", File("GIF89a..."u8.ToArray(), "image/gif", "logo.gif")), "file"));

        var big = new byte[CentreImage.LogoMaxBytes + 1];
        Png.CopyTo(big, 0);
        Assert.Equal(["too_large"], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding/logo", File(big)), "file"));
        Assert.Equal(["required"], await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, "/api/branding/logo", new MultipartFormDataContent { { new StringContent("x"), "other" } }), "file"));

        var webp = "RIFF\0\0\0\0WEBPVP8 "u8.ToArray();
        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding/logo", File(webp, "image/webp", "logo.webp")));
        Assert.False((await ReadAsync<BrandingSettings>(await manager.GetAsync("/api/branding"))).HasLoginImage);
    }

    // ---- Advanced branding ----------------------------------------------------------------

    [Fact]
    public async Task Top_navigation_and_the_sign_in_picture_need_advanced_branding()
    {
        using var admin = await AdminAsync();
        var basic = await CentreAsync(admin);
        using (basic.Manager)
        {
            Assert.Equal(["not_in_plan"], await ErrorsAsync(await basic.Manager.SendAsync(HttpMethod.Put, "/api/branding", Look(layout: 2)), "layout"));
            Assert.Equal(["not_in_plan"], await ErrorsAsync(await basic.Manager.SendAsync(HttpMethod.Put, "/api/branding", Look(loginStyle: 3)), "loginStyle"));
            Assert.Equal(["not_in_plan"], await ErrorsAsync(await basic.Manager.SendAsync(HttpMethod.Put, "/api/branding/login-image", File(Png)), "file"));
        }

        var full = await CentreAsync(admin, Plan.FullId, advanced: true);
        using var manager = full.Manager;
        Assert.Equal(["missing_image"], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding", Look(loginStyle: 3)), "loginStyle"));

        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding/login-image", File(Jpeg, "image/jpeg", "hall.jpg")));
        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding", Look(layout: 2, loginStyle: 3)));
        var look = await LookAsync(full.Host);
        Assert.Equal(BrandingLayout.TopNav, look.Layout);
        Assert.Equal(LoginStyle.Image, look.LoginStyle);
        Assert.StartsWith("/api/centre/login-image?v=", look.LoginImageUrl, StringComparison.Ordinal);
        var imageUrl = look.LoginImageUrl!;

        // Switched off: the choices are kept but no longer applied, and the picture is not served.
        using (var off = await manager.SendAsync(HttpMethod.Put, "/api/features/advanced_branding", new { enabled = false }))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        look = await LookAsync(full.Host);
        Assert.Equal(BrandingLayout.Sidebar, look.Layout);
        Assert.Equal(LoginStyle.Accent, look.LoginStyle);
        Assert.Null(look.LoginImageUrl);
        using (var visitor = new BrowserSession(fixture.Factory, full.Host))
        using (var hidden = await visitor.GetAsync(imageUrl))
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        var stored = await ReadAsync<BrandingSettings>(await manager.GetAsync("/api/branding"));
        Assert.Equal(BrandingLayout.TopNav, stored.Layout);
        Assert.False(stored.AdvancedEnabled);
    }

    [Fact]
    public async Task Removing_the_sign_in_picture_drops_the_picture_style()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin, Plan.FullId, advanced: true);
        using var manager = centre.Manager;
        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding/login-image", File(Png)));
        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding", Look(loginStyle: 3)));

        var removed = await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Delete, "/api/branding/login-image", null));
        Assert.Equal(LoginStyle.Accent, removed.LoginStyle);
        Assert.False(removed.HasLoginImage);
    }

    // ---- Who can change it, and whose look it is -----------------------------------------

    [Fact]
    public async Task Only_managers_change_the_look_and_only_of_their_own_centre()
    {
        using var admin = await AdminAsync();
        var first = await CentreAsync(admin);
        var second = await CentreAsync(admin);
        using var firstManager = first.Manager;
        using var secondManager = second.Manager;

        await ReadAsync<BrandingSettings>(await firstManager.SendAsync(HttpMethod.Put, "/api/branding", Look(primaryColor: "#7a1f5c")));
        await ReadAsync<BrandingSettings>(await firstManager.SendAsync(HttpMethod.Put, "/api/branding/logo", File(Png)));

        Assert.Null((await LookAsync(second.Host)).PrimaryColor);
        using (var visitor = new BrowserSession(fixture.Factory, second.Host))
        using (var none = await visitor.GetAsync("/api/centre/logo?v=1"))
        {
            Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        }

        await ReadAsync<BrandingSettings>(await secondManager.SendAsync(HttpMethod.Put, "/api/branding", Look(primaryColor: "#1d4ed8")));
        Assert.Equal("#7a1f5c", (await LookAsync(first.Host)).PrimaryColor);

        using var employee = new BrowserSession(fixture.Factory, "alnoor.test");
        using (var login = await employee.LoginAsync("01000000002", TestUsers.Password))
        {
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        using (var forbidden = await employee.SendAsync(HttpMethod.Put, "/api/branding", Look(primaryColor: "#000000")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        using var anonymous = new BrowserSession(fixture.Factory, first.Host);
        await anonymous.StartAsync();
        using var signedOut = await anonymous.SendAsync(HttpMethod.Put, "/api/branding/logo", File(Png));
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
    }

    [Fact]
    public async Task Platform_admins_set_a_centre_look_and_it_is_audited_as_theirs()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;
        var url = $"/api/platform/centres/{centre.Id}/branding";

        await ReadAsync<BrandingSettings>(await admin.SendAsync(HttpMethod.Put, url, Look(primaryColor: "#b45309", receiptFooter: "Footer")));
        var settings = await ReadAsync<BrandingSettings>(await admin.SendAsync(HttpMethod.Put, url + "/logo", File(Png)));
        Assert.True(settings.HasLogo);
        Assert.Equal("#b45309", (await LookAsync(centre.Host)).PrimaryColor);

        using (var preview = await admin.GetAsync(url + "/logo?v=1"))
        {
            Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
            Assert.Equal(Png, await preview.Content.ReadAsByteArrayAsync());
        }

        Assert.Equal(["not_in_plan"], await ErrorsAsync(await admin.SendAsync(HttpMethod.Put, url, Look(layout: 2)), "layout"));
        using (var unknownImage = await admin.SendAsync(HttpMethod.Put, url + "/banner", File(Png)))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknownImage.StatusCode);
        }

        using (var unknownCentre = await admin.GetAsync("/api/platform/centres/999999/branding"))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknownCentre.StatusCode);
        }

        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding", Look(primaryColor: "#b45309")));

        // Read on the platform site: the centre's own view of the trail is a full-plan feature.
        var trail = (await ReadAsync<PagedResult<AuditItem>>(await admin.GetAsync($"/api/platform/centres/{centre.Id}/audit?area=settings"))).Items;
        Assert.Equal([AuditActions.BrandingSet, AuditActions.LogoSet, AuditActions.BrandingSet], trail.Select(e => e.Action));
        Assert.Equal([false, true, true], trail.Select(e => e.ByPlatform));
        Assert.Equal("Platform Admin", trail[1].ActorName);
        Assert.Contains("#b45309", trail[2].Details, StringComparison.Ordinal);
    }

    // ---- Designs (theme_switcher) and the fine-tuning sections ---------------------------------

    private static readonly string[] OnlyTabler = ["tabler"];

    private static readonly string[] ThreeDesigns = ["urbix", "sneat", "shams"];

    private sealed record ThemesLook(string[] Allowed, string Default);

    private sealed record TokensLook(string? PrimaryHoverColor, string? AccentColor, string? TextColor, string? PageColor, int? FontSize, int? Radius);

    private sealed record CentreThemes(ThemesLook Themes, TokensLook Tokens);

    private sealed record CentreWithThemes(string[] Features, CentreThemes Branding);

    private async Task<CentreWithThemes> CentreViewAsync(string host)
    {
        using var visitor = new BrowserSession(fixture.Factory, host);
        return await ReadAsync<CentreWithThemes>(await visitor.GetAsync("/api/centre"));
    }

    [Fact]
    public async Task Only_the_platform_switches_the_design_switcher_and_picks_the_designs()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;
        var url = $"/api/platform/centres/{centre.Id}";

        // A new centre may use every design, opens in the default one and has no switcher.
        var fresh = await CentreViewAsync(centre.Host);
        Assert.DoesNotContain("theme_switcher", fresh.Features);
        Assert.Equal(["tabler"], fresh.Branding.Themes.Allowed);
        Assert.Equal("tabler", fresh.Branding.Themes.Default);
        var own = await ReadAsync<BrandingSettings>(await manager.GetAsync("/api/branding"));
        Assert.Equal(BrandingThemes.All, own.Themes.Allowed);

        // Managers can neither switch the feature nor choose which designs are allowed.
        Assert.Contains("platform_only", await ErrorsAsync(
            await manager.SendAsync(HttpMethod.Put, "/api/features/theme_switcher", new { enabled = true }), "key", HttpStatusCode.Conflict));
        Assert.Equal(["platform_only"], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { themes = new { allowed = OnlyTabler, @default = "tabler" } }), "allowedThemes"));

        // The platform picks three designs; while the switcher is off the centre sees only the default.
        await ReadAsync<BrandingSettings>(await admin.SendAsync(HttpMethod.Put, url + "/branding",
            new { themes = new { allowed = ThreeDesigns, @default = "sneat" } }));
        var off = await CentreViewAsync(centre.Host);
        Assert.Equal(["sneat"], off.Branding.Themes.Allowed);
        Assert.Equal("sneat", off.Branding.Themes.Default);

        await ReadAsync<EduCore.Infrastructure.Features.FeatureState>(await admin.SendAsync(HttpMethod.Put, url + "/features/theme_switcher", new { enabled = true }));
        var on = await CentreViewAsync(centre.Host);
        Assert.Contains("theme_switcher", on.Features);
        Assert.Equal(["urbix", "sneat", "shams"], on.Branding.Themes.Allowed);
        Assert.Equal("sneat", on.Branding.Themes.Default);

        var settings = await ReadAsync<BrandingSettings>(await admin.GetAsync(url + "/branding"));
        Assert.True(settings.ThemeSwitcherEnabled);
        Assert.Equal(["urbix", "sneat", "shams"], settings.Themes.Allowed);
    }

    [Fact]
    public async Task A_manager_picks_the_centres_design_among_the_allowed_ones()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;

        // A ready design, saved with the centre's own colour cleared so it shows as designed.
        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { colors = new { primaryColor = "#0e7c66" } }));
        var saved = await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { themes = new { @default = "shams" }, colors = new { primaryColor = (string?)null } }));
        Assert.Equal("shams", saved.Themes.Default);
        Assert.Equal(BrandingThemes.All, saved.Themes.Allowed);
        Assert.Null(saved.PrimaryColor);

        // Visitors open the centre in it; without the switcher they see only that one.
        var view = await CentreViewAsync(centre.Host);
        Assert.Equal(["shams"], view.Branding.Themes.Allowed);
        Assert.Equal("shams", view.Branding.Themes.Default);

        // Read on the platform site: the centre's own view of the trail is a full-plan feature.
        var trail = (await ReadAsync<PagedResult<AuditItem>>(await admin.GetAsync($"/api/platform/centres/{centre.Id}/audit?area=settings"))).Items;
        Assert.Equal(AuditActions.BrandingSet, trail[0].Action);
        Assert.False(trail[0].ByPlatform);
        Assert.Contains("\"Themes\"", trail[0].Details, StringComparison.Ordinal);
        Assert.Contains("shams", trail[0].Details, StringComparison.Ordinal);

        // Once the platform narrows the list, only those designs can be picked.
        await ReadAsync<BrandingSettings>(await admin.SendAsync(HttpMethod.Put, $"/api/platform/centres/{centre.Id}/branding",
            new { themes = new { allowed = ThreeDesigns, @default = "sneat" } }));
        Assert.Equal(["not_allowed"], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { themes = new { @default = "tabler" } }), "defaultTheme"));
        saved = await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { themes = new { @default = "urbix" } }));
        Assert.Equal("urbix", saved.Themes.Default);
        Assert.Equal(ThreeDesigns, saved.Themes.Allowed);
    }

    [Theory]
    [InlineData("neon", "out_of_range")]
    [InlineData("", "required")]
    public async Task A_managers_design_pick_is_checked(string chosen, string code)
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;
        Assert.Equal([code], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { themes = new { @default = chosen } }), "defaultTheme"));
        Assert.Equal("tabler", (await CentreViewAsync(centre.Host)).Branding.Themes.Default);
    }

    [Theory]
    [InlineData(new string[0], "tabler", "allowedThemes", "required")]
    [InlineData(new[] { "tabler", "neon" }, "tabler", "allowedThemes", "out_of_range")]
    [InlineData(new[] { "tabler", "tabler" }, "tabler", "allowedThemes", "duplicate")]
    [InlineData(new[] { "tabler", "brightleaf", "urbix", "sneat", "shams", "tabler" }, "tabler", "allowedThemes", "too_many")]
    [InlineData(new[] { "tabler", "urbix" }, "shams", "defaultTheme", "out_of_range")]
    [InlineData(new[] { "tabler" }, "", "defaultTheme", "required")]
    public async Task Design_choices_are_checked(string[] allowed, string chosen, string field, string code)
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        centre.Manager.Dispose();
        Assert.Contains(code, await ErrorsAsync(await admin.SendAsync(HttpMethod.Put, $"/api/platform/centres/{centre.Id}/branding",
            new { themes = new { allowed, @default = chosen } }), field));
    }

    [Fact]
    public async Task Saving_one_section_keeps_the_others()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;

        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { colors = new { primaryColor = "#0e7c66", primaryHoverColor = "#0a5c4c", accentColor = "#b45309" } }));
        await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { fonts = new { font = 2, fontSize = 15, lineHeight = 160 } }));
        var saved = await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { shape = new { radius = 4, density = 2, shadow = 1 } }));

        Assert.Equal("#0e7c66", saved.PrimaryColor);
        Assert.Equal("#0a5c4c", saved.Tokens.PrimaryHoverColor);
        Assert.Equal(BrandingFont.System, saved.Tokens.Font);
        Assert.Equal(15, saved.Tokens.FontSize);
        Assert.Equal(4, saved.Tokens.Radius);
        Assert.Equal(BrandingDensity.Compact, saved.Density);
        Assert.Equal(BrandingShadow.None, saved.Tokens.Shadow);

        var view = await CentreViewAsync(centre.Host);
        Assert.Equal("#b45309", view.Branding.Tokens.AccentColor);
        Assert.Equal(15, view.Branding.Tokens.FontSize);

        // An empty section goes back to the design's own values.
        saved = await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding", new { fonts = new { } }));
        Assert.Null(saved.Tokens.FontSize);
        Assert.Equal(4, saved.Tokens.Radius);
    }

    [Theory]
    [InlineData("colors", "primaryHoverColor", "#e6f0ff", "primaryHoverColor", "low_contrast")]
    [InlineData("colors", "accentColor", "#fff3b0", "accentColor", "low_contrast")]
    [InlineData("fonts", "fontSize", "40", "fontSize", "out_of_range")]
    [InlineData("fonts", "lineHeight", "100", "lineHeight", "out_of_range")]
    [InlineData("shape", "radius", "30", "radius", "out_of_range")]
    [InlineData("shape", "shadow", "9", "shadow", "out_of_range")]
    public async Task Fine_tuning_is_checked(string section, string key, string value, string field, string code)
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;

        object parsed = value.StartsWith('#') ? value : int.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        var fields = new Dictionary<string, object> { [key] = parsed };
        if (section == "colors")
        {
            fields["primaryColor"] = "#1d4ed8";
        }

        Assert.Equal([code], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new Dictionary<string, object> { [section] = fields }), field));
    }

    [Fact]
    public async Task A_hover_shade_needs_the_centre_colour()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;
        Assert.Equal(["required"], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { colors = new { primaryHoverColor = "#0a5c4c" } }), "primaryColor"));
    }

    [Fact]
    public async Task Text_and_surface_colours_are_set_together_and_must_read_without_glare()
    {
        using var admin = await AdminAsync();
        var centre = await CentreAsync(admin);
        using var manager = centre.Manager;

        object Set(string text = "#1f2430", string muted = "#5b6472", string page = "#f5f6f8", string card = "#fbfbfc", string border = "#d5dae1") =>
            new { textColors = new { textColor = text, mutedTextColor = muted, pageColor = page, cardColor = card, borderColor = border } };

        Assert.Equal(["required"], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding",
            new { textColors = new { textColor = "#1f2430" } }), "pageColor"));
        Assert.Equal(["too_bright"], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding", Set(card: "#ffffff")), "cardColor"));
        Assert.Equal(["low_contrast"], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding", Set(muted: "#a0a8b3")), "mutedTextColor"));
        Assert.Equal(["low_contrast"], await ErrorsAsync(await manager.SendAsync(HttpMethod.Put, "/api/branding", Set(border: "#f3f4f6")), "borderColor"));

        var saved = await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding", Set()));
        Assert.Equal("#f5f6f8", saved.Tokens.PageColor);
        Assert.Equal("#1f2430", (await CentreViewAsync(centre.Host)).Branding.Tokens.TextColor);

        // An empty set goes back to the design's colours.
        saved = await ReadAsync<BrandingSettings>(await manager.SendAsync(HttpMethod.Put, "/api/branding", new { textColors = new { } }));
        Assert.Null(saved.Tokens.TextColor);
    }
}
