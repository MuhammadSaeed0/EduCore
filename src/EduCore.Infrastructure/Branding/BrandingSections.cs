using EduCore.Domain.Branding;
using EduCore.Infrastructure.Common;

namespace EduCore.Infrastructure.Branding;

/// <summary>The designs the client ships (client/src/themes). Ids are stable: they are stored.</summary>
public static class BrandingThemes
{
    public const string Default = "tabler";

    public static readonly IReadOnlyList<string> All = ["tabler", "brightleaf", "urbix", "sneat", "shams"];

    public static IReadOnlyList<string> Parse(string? stored) =>
        string.IsNullOrEmpty(stored) ? [] : stored.Split(',', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>Layout, sign-in page and receipt footer.</summary>
/// <param name="Layout">Null keeps the default (sidebar).</param>
public sealed record GeneralInput(BrandingLayout? Layout, LoginStyle? LoginStyle, string? ReceiptFooter);

/// <summary>Main colours. Empty or null: the design's own.</summary>
public sealed record ColorsInput(string? PrimaryColor, string? PrimaryHoverColor, string? AccentColor);

/// <summary>Text and surface colours, all five together or none (empty: the design's own).</summary>
public sealed record TextColorsInput(string? TextColor, string? MutedTextColor, string? PageColor, string? CardColor, string? BorderColor);

/// <summary>Typeface, base size (px) and line height (hundredths). Null: the design's own.</summary>
public sealed record FontsInput(BrandingFont? Font, int? FontSize, int? LineHeight);

/// <summary>Corner radius (px), density and shadow. Null radius and shadow: the design's own.</summary>
public sealed record ShapeInput(int? Radius, BrandingDensity? Density, BrandingShadow? Shadow);

/// <summary>
/// The designs a centre may use, in order, and the one it opens in. The list is the platform's;
/// a manager sends only <paramref name="Default"/>, one of the designs the platform allows.
/// </summary>
public sealed record ThemesInput(IReadOnlyList<string>? Allowed, string? Default);

/// <summary>
/// A change to a centre's look, one section per tab of the editor. Every section that is present
/// replaces that section; absent sections keep what is stored, so saving one tab never overwrites
/// another.
/// </summary>
public sealed record BrandingInput(
    GeneralInput? General = null,
    ColorsInput? Colors = null,
    TextColorsInput? TextColors = null,
    FontsInput? Fonts = null,
    ShapeInput? Shape = null,
    ThemesInput? Themes = null);

/// <summary>Fine tuning on top of the design; null values leave the design's own.</summary>
public sealed record BrandingTokens(
    string? PrimaryHoverColor,
    string? AccentColor,
    string? TextColor,
    string? MutedTextColor,
    string? PageColor,
    string? CardColor,
    string? BorderColor,
    BrandingFont? Font,
    int? FontSize,
    int? LineHeight,
    int? Radius,
    BrandingShadow? Shadow)
{
    public static BrandingTokens From(BrandingLook branding) => new(
        branding.PrimaryHoverColor,
        branding.AccentColor,
        branding.TextColor,
        branding.MutedTextColor,
        branding.PageColor,
        branding.CardColor,
        branding.BorderColor,
        branding.Font,
        branding.FontSize,
        branding.LineHeight,
        branding.Radius,
        branding.Shadow);
}

/// <summary>Designs offered to the centre, in order, and the one it opens in.</summary>
public sealed record BrandingThemeChoice(IReadOnlyList<string> Allowed, string Default)
{
    /// <summary>What is stored. Until the platform narrows the list, every design is allowed.</summary>
    public static BrandingThemeChoice Stored(BrandingLook branding)
    {
        var fallback = branding.DefaultTheme ?? BrandingThemes.Default;
        var allowed = BrandingThemes.Parse(branding.AllowedThemes);
        return new BrandingThemeChoice(allowed.Count == 0 ? BrandingThemes.All : allowed, fallback);
    }
}

/// <summary>Checks for each section; each returns the normalised values or adds errors.</summary>
internal static class BrandingRules
{
    public const int MinFontSize = 13;
    public const int MaxFontSize = 18;
    public const int MinLineHeight = 130;
    public const int MaxLineHeight = 190;
    public const int MaxRadius = 16;

    /// <summary>"#rrggbb" or null for empty; adds invalid_color for anything else.</summary>
    public static string? Color(string? value, string field, ValidationErrors errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var color = BrandingColors.Normalize(value);
        if (color is null)
        {
            errors.Add(field, ErrorCodes.InvalidColor);
        }

        return color;
    }

    public static (string? Primary, string? Hover, string? Accent) Colors(ColorsInput input, ValidationErrors errors)
    {
        var primary = Color(input.PrimaryColor, "primaryColor", errors);
        var hover = Color(input.PrimaryHoverColor, "primaryHoverColor", errors);
        var accent = Color(input.AccentColor, "accentColor", errors);

        if (primary is not null && !BrandingColors.IsReadable(primary))
        {
            errors.Add("primaryColor", ErrorCodes.LowContrast);
        }

        if (hover is not null)
        {
            if (primary is null)
            {
                // The hover shade goes with the centre's own colour; the design's colour has its own.
                if (string.IsNullOrWhiteSpace(input.PrimaryColor))
                {
                    errors.Add("primaryColor", ErrorCodes.Required);
                }
            }
            else if (BrandingColors.Contrast(BrandingColors.Palette(primary).PrimaryText, hover) < BrandingColors.TextContrast)
            {
                // The button text stays the same under the pointer, so it must read on the hover shade too.
                errors.Add("primaryHoverColor", ErrorCodes.LowContrast);
            }
        }

        if (accent is not null && !BrandingColors.IsReadable(accent))
        {
            errors.Add("accentColor", ErrorCodes.LowContrast);
        }

        return (primary, hover, accent);
    }

    public static TextColorsInput? TextColors(TextColorsInput input, ValidationErrors errors)
    {
        var text = Color(input.TextColor, "textColor", errors);
        var muted = Color(input.MutedTextColor, "mutedTextColor", errors);
        var page = Color(input.PageColor, "pageColor", errors);
        var card = Color(input.CardColor, "cardColor", errors);
        var border = Color(input.BorderColor, "borderColor", errors);
        (string Field, string? Value)[] all =
            [("textColor", text), ("mutedTextColor", muted), ("pageColor", page), ("cardColor", card), ("borderColor", border)];

        if (all.All(c => c.Value is null))
        {
            return null;
        }

        if (errors.Any)
        {
            return null;
        }

        // A partial set would mix with whichever design is in use and could not be checked.
        foreach (var (field, value) in all.Where(c => c.Value is null))
        {
            errors.Add(field, ErrorCodes.Required);
        }

        if (errors.Any)
        {
            return null;
        }

        foreach (var (field, surface) in new[] { ("pageColor", page!), ("cardColor", card!) })
        {
            if (BrandingColors.Luminance(surface) > BrandingColors.MaxSurfaceLuminance)
            {
                errors.Add(field, ErrorCodes.TooBright);
            }
        }

        foreach (var (field, ink) in new[] { ("textColor", text!), ("mutedTextColor", muted!) })
        {
            if (BrandingColors.Contrast(ink, card!) < BrandingColors.TextContrast
                || BrandingColors.Contrast(ink, page!) < BrandingColors.TextContrast)
            {
                errors.Add(field, ErrorCodes.LowContrast);
            }
        }

        if (BrandingColors.Contrast(border!, card!) < BrandingColors.BorderContrast
            || BrandingColors.Luminance(border!) >= BrandingColors.Luminance(page!))
        {
            errors.Add("borderColor", ErrorCodes.LowContrast);
        }

        return new TextColorsInput(text, muted, page, card, border);
    }

    public static void Fonts(FontsInput input, ValidationErrors errors)
    {
        if (input.Font is { } font && !Enum.IsDefined(font))
        {
            errors.Add("font", ErrorCodes.OutOfRange);
        }

        if (input.FontSize is { } size && (size < MinFontSize || size > MaxFontSize))
        {
            errors.Add("fontSize", ErrorCodes.OutOfRange);
        }

        if (input.LineHeight is { } line && (line < MinLineHeight || line > MaxLineHeight))
        {
            errors.Add("lineHeight", ErrorCodes.OutOfRange);
        }
    }

    public static void Shape(ShapeInput input, ValidationErrors errors)
    {
        if (input.Radius is { } radius && (radius < 0 || radius > MaxRadius))
        {
            errors.Add("radius", ErrorCodes.OutOfRange);
        }

        if (input.Density is { } density && !Enum.IsDefined(density))
        {
            errors.Add("density", ErrorCodes.OutOfRange);
        }

        if (input.Shadow is { } shadow && !Enum.IsDefined(shadow))
        {
            errors.Add("shadow", ErrorCodes.OutOfRange);
        }
    }

    public static BrandingThemeChoice? Themes(ThemesInput input, ValidationErrors errors)
    {
        var allowed = (input.Allowed ?? []).Select(id => id?.Trim() ?? "").ToList();
        if (allowed.Count == 0)
        {
            errors.Add("allowedThemes", ErrorCodes.Required);
        }
        else if (allowed.Count > BrandingThemes.All.Count)
        {
            errors.Add("allowedThemes", ErrorCodes.TooMany);
        }
        else if (allowed.Any(id => !BrandingThemes.All.Contains(id)))
        {
            errors.Add("allowedThemes", ErrorCodes.OutOfRange);
        }
        else if (allowed.Distinct(StringComparer.Ordinal).Count() != allowed.Count)
        {
            errors.Add("allowedThemes", ErrorCodes.Duplicate);
        }

        var chosen = input.Default?.Trim();
        if (string.IsNullOrEmpty(chosen))
        {
            errors.Add("defaultTheme", ErrorCodes.Required);
        }
        else if (!allowed.Contains(chosen))
        {
            errors.Add("defaultTheme", ErrorCodes.OutOfRange);
        }

        return errors.Any ? null : new BrandingThemeChoice(allowed, chosen!);
    }

    /// <summary>
    /// A manager's pick: a known design. Whether the platform allows it is checked against what is
    /// stored when it is saved.
    /// </summary>
    public static string? ChosenTheme(ThemesInput input, ValidationErrors errors)
    {
        if (input.Allowed is not null)
        {
            errors.Add("allowedThemes", ErrorCodes.PlatformOnly);
        }

        var chosen = input.Default?.Trim();
        if (string.IsNullOrEmpty(chosen))
        {
            errors.Add("defaultTheme", ErrorCodes.Required);
        }
        else if (!BrandingThemes.All.Contains(chosen))
        {
            errors.Add("defaultTheme", ErrorCodes.OutOfRange);
        }

        return errors.Any ? null : chosen;
    }
}
