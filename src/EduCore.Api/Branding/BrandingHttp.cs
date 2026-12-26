using System.Globalization;
using EduCore.Domain.Branding;
using EduCore.Infrastructure.Branding;
using Microsoft.AspNetCore.Mvc;

namespace EduCore.Api.Branding;

/// <summary>The centre's look as the client applies it. Colours are null for the default colours.</summary>
public sealed record CentreBrandingResponse(
    string? PrimaryColor,
    string? PrimaryText,
    string? PrimaryDark,
    string? PrimaryDarkText,
    BrandingLayout Layout,
    BrandingDensity Density,
    LoginStyle LoginStyle,
    string? LogoUrl,
    string? LoginImageUrl,
    string? ReceiptFooter,
    BrandingTokens Tokens,
    BrandingThemeChoice Themes);

internal static class BrandingHttp
{
    /// <summary>Uploads larger than this are refused before they are read.</summary>
    public const long RequestLimit = BrandingImage.LoginImageMaxBytes + (64 * 1024);

    public static CentreBrandingResponse ToResponse(BrandingView view, string imageBase) => new(
        view.Palette?.Primary,
        view.Palette?.PrimaryText,
        view.Palette?.PrimaryDark,
        view.Palette?.PrimaryDarkText,
        view.Layout,
        view.Density,
        view.LoginStyle,
        view.LogoVersion is { } logo ? Url(imageBase, "logo", logo) : null,
        view.LoginImageVersion is { } login ? Url(imageBase, "login-image", login) : null,
        view.ReceiptFooter,
        view.Tokens,
        view.Themes);

    /// <summary>Reads an uploaded file into memory, at most one byte past the kind's limit (the
    /// service then refuses it as too large). Null when no file was sent.</summary>
    public static async Task<byte[]?> ReadAsync(IFormFile? file, CentreImageKind kind, CancellationToken cancellationToken)
    {
        if (file is null)
        {
            return null;
        }

        var limit = BrandingService.MaxBytes(kind);
        if (file.Length > limit)
        {
            return new byte[limit + 1];
        }

        await using var source = file.OpenReadStream();
        using var copy = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
        {
            copy.Write(buffer, 0, read);
            if (copy.Length > limit)
            {
                break;
            }
        }

        return copy.ToArray();
    }

    /// <summary>The three app icons of one request.</summary>
    public static async Task<AppIconsInput> ReadAppIconsAsync(IFormFile? icon180, IFormFile? icon192, IFormFile? icon512, CancellationToken cancellationToken) => new(
        await ReadAsync(icon180, CentreImageKind.AppIcon180, cancellationToken),
        await ReadAsync(icon192, CentreImageKind.AppIcon192, cancellationToken),
        await ReadAsync(icon512, CentreImageKind.AppIcon512, cancellationToken));

    /// <summary>Serves a stored picture under its checked type, never sniffed or run as a document.
    /// Cached for a year when asked for by its current version (the URL changes with each upload).</summary>
    public static ActionResult Serve(HttpResponse response, StoredImage? image, int? requestedVersion)
    {
        if (image is null)
        {
            return new NotFoundResult();
        }

        Protect(response, image, requestedVersion);
        return new FileContentResult(image.Data, image.ContentType);
    }

    /// <summary>The headers a stored picture is served with (see <see cref="Serve"/>).</summary>
    public static void Protect(HttpResponse response, StoredImage image, int? requestedVersion)
    {
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
        response.Headers.CacheControl = requestedVersion == image.Version
            ? "public, max-age=31536000, immutable"
            : "no-cache";
    }

    public static CentreImageKind? ImageKind(string image) => image switch
    {
        "logo" => CentreImageKind.Logo,
        "login-image" => CentreImageKind.LoginImage,
        _ => null,
    };

    private static string Url(string imageBase, string name, int version) =>
        string.Create(CultureInfo.InvariantCulture, $"{imageBase}/{name}?v={version}");
}
