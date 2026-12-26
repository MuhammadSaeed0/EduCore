using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Serialization;
using EduCore.Infrastructure.Branding;
using EduCore.Infrastructure.Tenancy;

namespace EduCore.Api.Branding;

/// <summary>
/// What a phone needs to install the site as an app: its manifest and icons, in the look of the
/// site the request came to (a centre's, or the platform's own). The addresses are the same on
/// every site; the answer follows the host. All of it is public, like the sign-in page.
/// </summary>
public static class AppManifest
{
    /// <summary>What the platform administration site calls itself.</summary>
    private const string PlatformName = "إدارة المنصة";

    // The client's defaults (branding.ts, themes/tabler.css).
    private const string DefaultColor = "#1f5fae";
    private const string DefaultPageColor = "#f5f6f8";

    /// <summary>Shown under the icon; phones cut longer names.</summary>
    private const int ShortNameLength = 12;

    /// <summary>For phones that take no letter icon (iOS), until there is a logo. A client asset.</summary>
    private const string NeutralIcon = "icons/app-180.png";

    /// <summary>Words that open many centre names and say nothing about this one (centreInitial in branding.ts).</summary>
    private static readonly HashSet<string> GenericWords =
        new(["سنتر", "مركز", "أكاديمية", "اكاديمية", "مدرسة", "مجموعة"], StringComparer.Ordinal);

    public static void MapInstallableApp(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/manifest.webmanifest", ManifestAsync).AllowAnonymous();
        endpoints.MapGet("/app-icons/letter.svg", LetterAsync).AllowAnonymous();
        endpoints.MapGet("/app-icons/{size:int}.png", IconAsync).AllowAnonymous();
    }

    /// <summary>The first letter of the first distinctive word, without "ال", as the site shows it.</summary>
    public static string Initial(string name)
    {
        var words = Words(name);
        var word = Array.Find(words, w => !GenericWords.Contains(w)) ?? words.FirstOrDefault() ?? "";
        var bare = word.StartsWith("ال", StringComparison.Ordinal) && word.Length > 3 ? word[2..] : word;
        return bare.EnumerateRunes().Select(r => Rune.ToUpperInvariant(r).ToString()).FirstOrDefault() ?? "";
    }

    /// <summary>As many of the name's first words as fit under an icon, and never less than one.</summary>
    public static string ShortName(string name)
    {
        var words = Words(name);
        var kept = words.FirstOrDefault() ?? "";
        foreach (var word in words.Skip(1))
        {
            if (kept.Length + 1 + word.Length > ShortNameLength)
            {
                break;
            }

            kept += " " + word;
        }

        return kept;
    }

    /// <summary>A plain square with a letter; the square reaches the edges, so any mask fits it.</summary>
    public static string LetterIcon(string letter, string background, string text) =>
        $"""
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 512 512" width="512" height="512"><rect width="512" height="512" fill="{background}"/><text x="256" y="256" fill="{text}" font-family="'Segoe UI', Tahoma, 'Noto Sans Arabic', sans-serif" font-size="260" font-weight="700" text-anchor="middle" dominant-baseline="central">{WebUtility.HtmlEncode(letter)}</text></svg>
        """;

    private static string[] Words(string name) =>
        name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static BrandingService Branding(HttpContext context, ITenantContext tenant) =>
        tenant.IsPlatform
            ? context.RequestServices.GetRequiredKeyedService<BrandingService>(BrandingKeys.Platform)
            : context.RequestServices.GetRequiredService<BrandingService>();

    private static string Name(ITenantContext tenant) => tenant.IsPlatform ? PlatformName : tenant.Tenant.Name;

    private static async Task<IResult> ManifestAsync(HttpContext context, ITenantContext tenant, CancellationToken cancellationToken)
    {
        var look = await Branding(context, tenant).GetAppLookAsync(cancellationToken);
        var name = Name(tenant);
        context.Response.Headers.CacheControl = "no-cache";
        return Results.Json(
            new Manifest(
                Id: "/",
                name,
                ShortName(name),
                Lang: "ar",
                Dir: "rtl",
                StartUrl: "/",
                Scope: "/",
                Display: "standalone",
                look.Palette?.Primary ?? DefaultColor,
                look.PageColor ?? DefaultPageColor,
                Icons(look, name)),
            contentType: "application/manifest+json");
    }

    private static ManifestIcon[] Icons(AppLook look, string name)
    {
        string[] purposes = ["any", "maskable"];
        if (look.IconVersion is { } version)
        {
            int[] sizes = [192, 512];
            return [.. sizes.SelectMany(size => purposes.Select(purpose => new ManifestIcon(
                string.Create(CultureInfo.InvariantCulture, $"/app-icons/{size}.png?v={version}"),
                string.Create(CultureInfo.InvariantCulture, $"{size}x{size}"),
                "image/png",
                purpose)))];
        }

        // The address changes with what is drawn, so an installed app notices a new colour or name.
        var letter = $"/app-icons/letter.svg?c={Uri.EscapeDataString((look.Palette?.Primary ?? DefaultColor)[1..])}&l={Uri.EscapeDataString(Initial(name))}";
        return [.. purposes.Select(purpose => new ManifestIcon(letter, "any", "image/svg+xml", purpose))];
    }

    private static async Task<IResult> LetterAsync(HttpContext context, ITenantContext tenant, CancellationToken cancellationToken)
    {
        var look = await Branding(context, tenant).GetAppLookAsync(cancellationToken);
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        // Drawn from the site's own look: what the address says is never used.
        return Results.Text(
            LetterIcon(Initial(Name(tenant)), look.Palette?.Primary ?? DefaultColor, look.Palette?.PrimaryText ?? "#ffffff"),
            "image/svg+xml",
            Encoding.UTF8);
    }

    private static async Task<IResult> IconAsync(int size, int? v, HttpContext context, ITenantContext tenant, IWebHostEnvironment environment, CancellationToken cancellationToken)
    {
        var image = await Branding(context, tenant).GetAppIconAsync(size, cancellationToken);
        if (image is not null)
        {
            BrandingHttp.Protect(context.Response, image, v);
            return Results.Bytes(image.Data, image.ContentType);
        }

        var neutral = environment.WebRootFileProvider.GetFileInfo(NeutralIcon);
        if (size != 180 || !neutral.Exists)
        {
            return Results.NotFound();
        }

        context.Response.Headers.CacheControl = "no-cache";
        return Results.Stream(neutral.CreateReadStream(), "image/png");
    }

    private sealed record Manifest(
        string Id,
        string Name,
        [property: JsonPropertyName("short_name")] string ShortName,
        string Lang,
        string Dir,
        [property: JsonPropertyName("start_url")] string StartUrl,
        string Scope,
        string Display,
        [property: JsonPropertyName("theme_color")] string ThemeColor,
        [property: JsonPropertyName("background_color")] string BackgroundColor,
        IReadOnlyList<ManifestIcon> Icons);

    private sealed record ManifestIcon(string Src, string Sizes, string Type, string Purpose);
}
