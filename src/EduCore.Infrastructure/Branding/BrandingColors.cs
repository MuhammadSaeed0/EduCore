using System.Buffers.Binary;
using System.Globalization;
using System.Text.RegularExpressions;

namespace EduCore.Infrastructure.Branding;

/// <summary>The colours derived from a centre's primary colour, for light and dark screens.</summary>
/// <param name="Primary">Buttons, links and highlights on light screens.</param>
/// <param name="PrimaryText">Text on a <paramref name="Primary"/> background.</param>
/// <param name="PrimaryDark">The same role on dark screens: lightened until it reads on the dark surface.</param>
/// <param name="PrimaryDarkText">Text on a <paramref name="PrimaryDark"/> background.</param>
public sealed record BrandingPalette(string Primary, string PrimaryText, string PrimaryDark, string PrimaryDarkText);

/// <summary>Colour checks (WCAG 2 contrast) for centre colours.</summary>
public static partial class BrandingColors
{
    /// <summary>The card surface the colour is drawn on (the softest card of the designs, see the
    /// client's src/themes). Kept in step with the designs so the contrast check stays true.</summary>
    public const string LightSurface = "#fbfbfc";

    public const string DarkSurface = "#12161b";

    /// <summary>WCAG minimum for user-interface components and large text.</summary>
    public const double MinimumContrast = 3.0;

    /// <summary>WCAG minimum for body text.</summary>
    public const double TextContrast = 4.5;

    /// <summary>Lightest a page or card may be (relative luminance): pure white glares over a long shift.</summary>
    public const double MaxSurfaceLuminance = 0.97;

    /// <summary>A border must stand out at least this much from the card it outlines.</summary>
    public const double BorderContrast = 1.25;

    /// <summary>"#RRGGBB" (any case) → "#rrggbb"; null when the text is not a colour.</summary>
    public static string? Normalize(string? value)
    {
        var text = value?.Trim() ?? "";
        return ColorPattern().IsMatch(text) ? text.ToLowerInvariant() : null;
    }

    /// <summary>Whether the colour stands out enough on the light page surface.</summary>
    public static bool IsReadable(string color) => Contrast(color, LightSurface) >= MinimumContrast;

    public static BrandingPalette Palette(string primary)
    {
        var dark = primary;
        for (var step = 1; step <= 20 && Contrast(dark, DarkSurface) < TextContrast; step++)
        {
            dark = Mix(primary, "#ffffff", step / 20.0);
        }

        return new BrandingPalette(primary, TextOn(primary, "#111827"), dark, TextOn(dark, "#0b1220"));
    }

    public static double Contrast(string a, string b)
    {
        var la = Luminance(a);
        var lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>The text colour the server puts on a background (white or the given dark).</summary>
    public static string TextOn(string background, string darkText) =>
        Contrast(background, "#ffffff") >= Contrast(background, darkText) ? "#ffffff" : darkText;

    /// <summary>WCAG relative luminance, 0 (black) to 1 (white).</summary>
    public static double Luminance(string color)
    {
        var (r, g, b) = Channels(color);
        return (0.2126 * Linear(r)) + (0.7152 * Linear(g)) + (0.0722 * Linear(b));
    }

    private static double Linear(int channel)
    {
        var c = channel / 255.0;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static string Mix(string from, string to, double amount)
    {
        var (r1, g1, b1) = Channels(from);
        var (r2, g2, b2) = Channels(to);
        int Blend(int x, int y) => (int)Math.Round(x + ((y - x) * amount));
        return string.Create(CultureInfo.InvariantCulture, $"#{Blend(r1, r2):x2}{Blend(g1, g2):x2}{Blend(b1, b2):x2}");
    }

    private static (int R, int G, int B) Channels(string color) => (
        int.Parse(color.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        int.Parse(color.AsSpan(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
        int.Parse(color.AsSpan(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

    [GeneratedRegex("^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex ColorPattern();
}

/// <summary>Recognises the allowed picture formats by their first bytes, never by name or declared type.</summary>
public static class ImageFormats
{
    /// <summary>Width and height as a PNG's own header gives them; null when it is not a PNG.</summary>
    public static (int Width, int Height)? PngSize(ReadOnlySpan<byte> data) =>
        Detect(data) == "image/png" && data.Length >= 24 && data.Slice(12, 4).SequenceEqual("IHDR"u8)
            ? (BinaryPrimitives.ReadInt32BigEndian(data[16..]), BinaryPrimitives.ReadInt32BigEndian(data[20..]))
            : null;

    public static string? Detect(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return "image/png";
        }

        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }

        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        return null;
    }
}
