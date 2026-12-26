using EduCore.Domain.Common;

namespace EduCore.Domain.Branding;

/// <summary>How the shell lays out the navigation.</summary>
public enum BrandingLayout
{
    Sidebar = 1,

    /// <summary>Navigation across the top. Advanced branding only.</summary>
    TopNav = 2,
}

/// <summary>Spacing of lists and forms.</summary>
public enum BrandingDensity
{
    Comfortable = 1,
    Compact = 2,
}

/// <summary>What the sign-in page looks like.</summary>
public enum LoginStyle
{
    Plain = 1,

    /// <summary>A band in the centre's colour.</summary>
    Accent = 2,

    /// <summary>The centre's own picture beside the form. Advanced branding only.</summary>
    Image = 3,
}

/// <summary>Typeface of the app. Null on the branding: the design's own.</summary>
public enum BrandingFont
{
    /// <summary>IBM Plex Sans Arabic, served by the app.</summary>
    PlexArabic = 1,

    /// <summary>The device's own interface font (Segoe UI, Tahoma).</summary>
    System = 2,
}

/// <summary>How strongly cards lift off the page. Null on the branding: the design's own.</summary>
public enum BrandingShadow
{
    None = 1,
    Soft = 2,
    Medium = 3,
}

/// <summary>
/// A look: colour, layout, sign-in style and receipt footer, and fine tuning on top of a design.
/// Stored once per centre (<see cref="CentreBranding"/>) and once for the platform site
/// (<see cref="PlatformBranding"/>), in separate tables so neither can change the other.
/// Images are stored apart, and only their versions here, so reading a look never loads image data.
/// </summary>
public abstract class BrandingLook
{
    public const int ColorLength = 7;
    public const int ReceiptFooterMaxLength = 150;
    public const int AllowedThemesMaxLength = 60;
    public const int ThemeIdMaxLength = 20;

    /// <summary>"#rrggbb", lower case; null for the default colour.</summary>
    public string? PrimaryColor { get; set; }

    public BrandingLayout Layout { get; set; } = BrandingLayout.Sidebar;

    public BrandingDensity Density { get; set; } = BrandingDensity.Comfortable;

    public LoginStyle LoginStyle { get; set; } = LoginStyle.Plain;

    public string? ReceiptFooter { get; set; }

    /// <summary>Changes with every new logo, so its URL changes and caches stay correct. Null: no logo.</summary>
    public int? LogoVersion { get; set; }

    public int? LoginImageVersion { get; set; }

    // ---- Fine tuning on top of the design. Null everywhere means "the design's own value". ----

    /// <summary>"#rrggbb": buttons under the pointer. Needs <see cref="PrimaryColor"/>.</summary>
    public string? PrimaryHoverColor { get; set; }

    /// <summary>"#rrggbb": the second colour (focus rings, highlights).</summary>
    public string? AccentColor { get; set; }

    /// <summary>Body text, muted text, page, card and border colours: set together or not at all.</summary>
    public string? TextColor { get; set; }

    public string? MutedTextColor { get; set; }

    public string? PageColor { get; set; }

    public string? CardColor { get; set; }

    public string? BorderColor { get; set; }

    public BrandingFont? Font { get; set; }

    /// <summary>Base text size in CSS pixels (13–18).</summary>
    public int? FontSize { get; set; }

    /// <summary>Line height in hundredths (130–190 → 1.3–1.9).</summary>
    public int? LineHeight { get; set; }

    /// <summary>Corner radius of controls in CSS pixels (0–16); cards use one and a half times it.</summary>
    public int? Radius { get; set; }

    public BrandingShadow? Shadow { get; set; }

    // ---- Designs. The platform sets the list; the platform or a manager picks the default. ----

    /// <summary>Allowed design ids, comma separated, in the order offered. Null: every design.</summary>
    public string? AllowedThemes { get; set; }

    /// <summary>The design the centre opens in, the only one while theme_switcher is off. Null: "tabler".</summary>
    public string? DefaultTheme { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }
}

/// <summary>A centre's look. At most one row per centre; without one the defaults apply.</summary>
public class CentreBranding : BrandingLook, ITenantEntity
{
    public int Id { get; set; }

    public int CentreId { get; set; }
}

/// <summary>
/// The platform administration site's own look. One row at most (<see cref="SingleId"/>); it is not
/// a tenant entity and no centre reads it.
/// </summary>
public class PlatformBranding : BrandingLook
{
    public const int SingleId = 1;

    public int Id { get; set; } = SingleId;
}

public enum CentreImageKind
{
    Logo = 1,
    LoginImage = 2,

    // Drawn from the logo for the home screen of a phone; they go with the logo they were drawn from.
    AppIcon180 = 3,
    AppIcon192 = 4,
    AppIcon512 = 5,
}

/// <summary>An uploaded picture (PNG, JPEG or WebP; checked by content, never by name).</summary>
public abstract class BrandingImage
{
    public const int ContentTypeMaxLength = 20;
    public const int LogoMaxBytes = 200 * 1024;
    public const int LoginImageMaxBytes = 1024 * 1024;

    /// <summary>Of each app icon, whatever its size.</summary>
    public const int AppIconMaxBytes = 300 * 1024;

    public int Id { get; set; }

    public CentreImageKind Kind { get; set; }

    public string ContentType { get; set; } = "";

    public byte[] Data { get; set; } = [];
}

/// <summary>A centre's picture.</summary>
public class CentreImage : BrandingImage, ITenantEntity
{
    public int CentreId { get; set; }
}

/// <summary>A picture of the platform site.</summary>
public class PlatformImage : BrandingImage;
