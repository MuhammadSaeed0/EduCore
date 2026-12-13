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

/// <summary>
/// A centre's look: colour, layout, sign-in style and receipt footer. At most one row per centre;
/// without one the defaults apply. Images are stored in <see cref="CentreImage"/>, and their
/// versions here, so reading the branding never loads image data.
/// </summary>
public class CentreBranding : ITenantEntity
{
    public const int ColorLength = 7;
    public const int ReceiptFooterMaxLength = 150;

    public int Id { get; set; }

    public int CentreId { get; set; }

    /// <summary>"#rrggbb", lower case; null for the default colour.</summary>
    public string? PrimaryColor { get; set; }

    public BrandingLayout Layout { get; set; } = BrandingLayout.Sidebar;

    public BrandingDensity Density { get; set; } = BrandingDensity.Comfortable;

    public LoginStyle LoginStyle { get; set; } = LoginStyle.Plain;

    public string? ReceiptFooter { get; set; }

    /// <summary>Changes with every new logo, so its URL changes and caches stay correct. Null: no logo.</summary>
    public int? LogoVersion { get; set; }

    public int? LoginImageVersion { get; set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime? UpdatedAtUtc { get; set; }
}

public enum CentreImageKind
{
    Logo = 1,
    LoginImage = 2,
}

/// <summary>An uploaded picture of a centre (PNG, JPEG or WebP; checked by content, never by name).</summary>
public class CentreImage : ITenantEntity
{
    public const int ContentTypeMaxLength = 20;
    public const int LogoMaxBytes = 200 * 1024;
    public const int LoginImageMaxBytes = 1024 * 1024;

    public int Id { get; set; }

    public int CentreId { get; set; }

    public CentreImageKind Kind { get; set; }

    public string ContentType { get; set; } = "";

    public byte[] Data { get; set; } = [];
}
