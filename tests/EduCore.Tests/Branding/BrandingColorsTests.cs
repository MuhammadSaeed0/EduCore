using EduCore.Infrastructure.Branding;

namespace EduCore.Tests.Branding;

public sealed class BrandingColorsTests
{
    [Theory]
    [InlineData("#1F5FAE", "#1f5fae")]
    [InlineData(" #0e7c66 ", "#0e7c66")]
    [InlineData("1f5fae", null)]
    [InlineData("#1f5fa", null)]
    [InlineData("#1f5fag", null)]
    [InlineData("rgb(0,0,0)", null)]
    public void Colours_are_hex_and_stored_in_lower_case(string input, string? expected) =>
        Assert.Equal(expected, BrandingColors.Normalize(input));

    [Theory]
    [InlineData("#1f5fae", true)]
    [InlineData("#000000", true)]
    [InlineData("#ffff00", false)]
    [InlineData("#ffffff", false)]
    [InlineData("#a3a3a3", false)]
    public void A_colour_must_stand_out_on_the_white_page(string color, bool readable) =>
        Assert.Equal(readable, BrandingColors.IsReadable(color));

    [Theory]
    [InlineData("#1f5fae")]
    [InlineData("#000000")]
    [InlineData("#7a1f5c")]
    [InlineData("#b45309")]
    public void The_palette_reads_on_both_screens(string color)
    {
        var palette = BrandingColors.Palette(color);
        Assert.Equal(color, palette.Primary);
        Assert.True(BrandingColors.Contrast(palette.PrimaryDark, BrandingColors.DarkSurface) >= 4.5);
        Assert.True(BrandingColors.Contrast(palette.Primary, palette.PrimaryText) >= 4.5 || palette.PrimaryText == "#ffffff");
        Assert.True(BrandingColors.Contrast(palette.PrimaryDark, palette.PrimaryDarkText) >= 4.5);
    }

    // The client draws its dark preview with a copy of this rule (core/branding.ts, paletteOf);
    // branding.spec.ts checks the same colours, so the two cannot drift apart.
    [Theory]
    [InlineData("#1f5fae", "#ffffff", "#5787c2", "#0b1220")]
    [InlineData("#7a1f5c", "#ffffff", "#a96d95", "#0b1220")]
    [InlineData("#0a0a2c", "#ffffff", "#848496", "#0b1220")]
    [InlineData("#14532d", "#ffffff", "#668f76", "#0b1220")]
    [InlineData("#ffd54f", "#111827", "#ffd54f", "#0b1220")]
    public void The_palette_matches_the_client_preview(string color, string text, string dark, string darkText) =>
        Assert.Equal(new BrandingPalette(color, text, dark, darkText), BrandingColors.Palette(color));

    [Fact]
    public void Black_on_white_is_21_to_1() =>
        Assert.Equal(21.0, BrandingColors.Contrast("#000000", "#ffffff"), 3);

    [Fact]
    public void Pictures_are_recognised_by_their_first_bytes()
    {
        Assert.Equal("image/png", ImageFormats.Detect([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0]));
        Assert.Equal("image/jpeg", ImageFormats.Detect([0xFF, 0xD8, 0xFF, 0xDB]));
        Assert.Equal("image/webp", ImageFormats.Detect("RIFF\0\0\0\0WEBPVP8 "u8));
        Assert.Null(ImageFormats.Detect("RIFF\0\0\0\0WAVEfmt "u8));
        Assert.Null(ImageFormats.Detect("<svg/>"u8));
        Assert.Null(ImageFormats.Detect([0x89, 0x50]));
        Assert.Null(ImageFormats.Detect([]));
    }
}
