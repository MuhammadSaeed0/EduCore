using EduCore.Domain.Branding;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Branding;

/// <summary>What the client applies: the effective look of the centre (defaults filled in, advanced
/// choices dropped while advanced branding is off). Colours are null for the default colours.</summary>
public sealed record BrandingView(
    BrandingPalette? Palette,
    BrandingLayout Layout,
    BrandingDensity Density,
    LoginStyle LoginStyle,
    int? LogoVersion,
    int? LoginImageVersion,
    string? ReceiptFooter);

/// <summary>What the centre chose, for the settings form, plus what currently applies.</summary>
public sealed record BrandingSettings(
    string? PrimaryColor,
    BrandingLayout Layout,
    BrandingDensity Density,
    LoginStyle LoginStyle,
    string? ReceiptFooter,
    bool HasLogo,
    bool HasLoginImage,
    bool AdvancedEnabled,
    BrandingView Effective);

/// <param name="PrimaryColor">"#rrggbb", or empty for the default colour.</param>
/// <param name="Layout">Null keeps the default (sidebar).</param>
public sealed record BrandingInput(
    string? PrimaryColor,
    BrandingLayout? Layout,
    BrandingDensity? Density,
    LoginStyle? LoginStyle,
    string? ReceiptFooter);

public sealed record StoredImage(string ContentType, byte[] Data, int Version);

/// <summary>How to reach the centre, as printed on receipts.</summary>
public sealed record CentreContact(string? Phone, string? Address);

/// <summary>
/// The look of the request's centre. Every centre has a colour, a logo, a density and a receipt
/// footer; the top navigation layout and the sign-in picture need the advanced branding feature.
/// Choices outside the feature are kept but not applied while it is off, like features on a plan
/// change. Platform admins use this service through a scope bound to the centre.
/// </summary>
public sealed class BrandingService(EduCoreDbContext db, FeatureService features, AuditLog audit)
{
    private const int Attempts = 2;

    public async Task<BrandingView> GetViewAsync(CancellationToken cancellationToken = default)
    {
        var branding = await db.CentreBrandings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        return Effective(branding, await features.IsEnabledAsync(FeatureKeys.AdvancedBranding, cancellationToken));
    }

    public async Task<BrandingSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        var branding = await db.CentreBrandings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? new CentreBranding();
        var advanced = await features.IsEnabledAsync(FeatureKeys.AdvancedBranding, cancellationToken);
        return new BrandingSettings(
            branding.PrimaryColor,
            branding.Layout,
            branding.Density,
            branding.LoginStyle,
            branding.ReceiptFooter,
            branding.LogoVersion is not null,
            branding.LoginImageVersion is not null,
            advanced,
            Effective(branding, advanced));
    }

    public async Task<Result<BrandingSettings>> UpdateAsync(BrandingInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        string? color = null;
        if (!string.IsNullOrWhiteSpace(input.PrimaryColor))
        {
            color = BrandingColors.Normalize(input.PrimaryColor);
            if (color is null)
            {
                errors.Add("primaryColor", ErrorCodes.InvalidColor);
            }
            else if (!BrandingColors.IsReadable(color))
            {
                errors.Add("primaryColor", ErrorCodes.LowContrast);
            }
        }

        var layout = input.Layout ?? BrandingLayout.Sidebar;
        var density = input.Density ?? BrandingDensity.Comfortable;
        var loginStyle = input.LoginStyle ?? LoginStyle.Plain;
        CheckDefined(layout, "layout", errors);
        CheckDefined(density, "density", errors);
        CheckDefined(loginStyle, "loginStyle", errors);
        var footer = Input.OptionalText(input.ReceiptFooter, CentreBranding.ReceiptFooterMaxLength, "receiptFooter", errors);

        var advanced = await features.IsEnabledAsync(FeatureKeys.AdvancedBranding, cancellationToken);
        if (!advanced && layout == BrandingLayout.TopNav)
        {
            errors.Add("layout", ErrorCodes.NotInPlan);
        }

        if (!advanced && loginStyle == LoginStyle.Image)
        {
            errors.Add("loginStyle", ErrorCodes.NotInPlan);
        }

        if (errors.Any)
        {
            return Result<BrandingSettings>.Invalid(errors);
        }

        return await ChangeAsync(branding =>
        {
            if (loginStyle == LoginStyle.Image && branding.LoginImageVersion is null)
            {
                return new ValidationErrors().Add("loginStyle", ErrorCodes.MissingImage);
            }

            branding.PrimaryColor = color;
            branding.Layout = layout;
            branding.Density = density;
            branding.LoginStyle = loginStyle;
            branding.ReceiptFooter = footer;
            audit.Record(AuditActions.BrandingSet, "branding", null, new
            {
                PrimaryColor = color,
                Layout = layout.ToString(),
                Density = density.ToString(),
                LoginStyle = loginStyle.ToString(),
                ReceiptFooter = footer,
            });
            return null;
        }, cancellationToken);
    }

    /// <summary>Stores a new logo or sign-in picture. The format is read from the bytes themselves.</summary>
    public async Task<Result<BrandingSettings>> SetImageAsync(CentreImageKind kind, byte[]? data, CancellationToken cancellationToken = default)
    {
        if (data is null || data.Length == 0)
        {
            return Result<BrandingSettings>.Invalid("file", ErrorCodes.Required);
        }

        if (data.Length > MaxBytes(kind))
        {
            return Result<BrandingSettings>.Invalid("file", ErrorCodes.TooLarge);
        }

        var contentType = ImageFormats.Detect(data);
        if (contentType is null)
        {
            return Result<BrandingSettings>.Invalid("file", ErrorCodes.InvalidImage);
        }

        if (kind == CentreImageKind.LoginImage && !await features.IsEnabledAsync(FeatureKeys.AdvancedBranding, cancellationToken))
        {
            return Result<BrandingSettings>.Invalid("file", ErrorCodes.NotInPlan);
        }

        return await ChangeAsync(async branding =>
        {
            var image = await db.CentreImages.FirstOrDefaultAsync(i => i.Kind == kind, cancellationToken);
            if (image is null)
            {
                image = new CentreImage { Kind = kind };
                db.CentreImages.Add(image);
            }

            image.ContentType = contentType;
            image.Data = data;
            if (kind == CentreImageKind.Logo)
            {
                branding.LogoVersion = (branding.LogoVersion ?? 0) + 1;
            }
            else
            {
                branding.LoginImageVersion = (branding.LoginImageVersion ?? 0) + 1;
            }

            audit.Record(kind == CentreImageKind.Logo ? AuditActions.LogoSet : AuditActions.LoginImageSet, "image", null,
                new { ContentType = contentType, Bytes = data.Length });
            return null;
        }, cancellationToken);
    }

    /// <summary>Removes the logo or sign-in picture. Removing the sign-in picture also drops the picture style.</summary>
    public Task<Result<BrandingSettings>> RemoveImageAsync(CentreImageKind kind, CancellationToken cancellationToken = default) =>
        ChangeAsync(async branding =>
        {
            var image = await db.CentreImages.FirstOrDefaultAsync(i => i.Kind == kind, cancellationToken);
            if (image is null)
            {
                return null;
            }

            db.CentreImages.Remove(image);
            if (kind == CentreImageKind.Logo)
            {
                branding.LogoVersion = null;
            }
            else
            {
                branding.LoginImageVersion = null;
                if (branding.LoginStyle == LoginStyle.Image)
                {
                    branding.LoginStyle = LoginStyle.Accent;
                }
            }

            audit.Record(kind == CentreImageKind.Logo ? AuditActions.LogoRemoved : AuditActions.LoginImageRemoved, "image", null);
            return null;
        }, cancellationToken);

    /// <summary>The stored picture, or null. The sign-in picture is served only while it applies.</summary>
    public async Task<StoredImage?> GetImageAsync(CentreImageKind kind, CancellationToken cancellationToken = default)
    {
        var view = await GetViewAsync(cancellationToken);
        var version = kind == CentreImageKind.Logo ? view.LogoVersion : view.LoginImageVersion;
        if (version is null)
        {
            return null;
        }

        var image = await db.CentreImages.AsNoTracking()
            .Where(i => i.Kind == kind)
            .Select(i => new { i.ContentType, i.Data })
            .FirstOrDefaultAsync(cancellationToken);
        return image is null ? null : new StoredImage(image.ContentType, image.Data, version.Value);
    }

    public async Task<CentreContact> ContactAsync(int centreId, CancellationToken cancellationToken = default) =>
        await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentreContact(c.Phone, c.Address))
            .FirstOrDefaultAsync(cancellationToken) ?? new CentreContact(null, null);

    public static int MaxBytes(CentreImageKind kind) =>
        kind == CentreImageKind.Logo ? CentreImage.LogoMaxBytes : CentreImage.LoginImageMaxBytes;

    private static BrandingView Effective(CentreBranding? branding, bool advanced)
    {
        branding ??= new CentreBranding();
        var loginStyle = branding.LoginStyle;
        if (loginStyle == LoginStyle.Image && (!advanced || branding.LoginImageVersion is null))
        {
            loginStyle = LoginStyle.Accent;
        }

        return new BrandingView(
            branding.PrimaryColor is { } color ? BrandingColors.Palette(color) : null,
            advanced ? branding.Layout : BrandingLayout.Sidebar,
            branding.Density,
            loginStyle,
            branding.LogoVersion,
            loginStyle == LoginStyle.Image ? branding.LoginImageVersion : null,
            branding.ReceiptFooter);
    }

    private static void CheckDefined<T>(T value, string field, ValidationErrors errors)
        where T : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            errors.Add(field, ErrorCodes.OutOfRange);
        }
    }

    private Task<Result<BrandingSettings>> ChangeAsync(Func<CentreBranding, ValidationErrors?> change, CancellationToken cancellationToken) =>
        ChangeAsync(branding => Task.FromResult(change(branding)), cancellationToken);

    /// <summary>Loads (or starts) the centre's branding row, applies the change and saves. Two first
    /// saves racing to create the row trip the unique index; the loser runs again on the new row.</summary>
    private async Task<Result<BrandingSettings>> ChangeAsync(Func<CentreBranding, Task<ValidationErrors?>> change, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var branding = await db.CentreBrandings.FirstOrDefaultAsync(cancellationToken);
            if (branding is null)
            {
                branding = new CentreBranding();
                db.CentreBrandings.Add(branding);
            }

            var errors = await change(branding);
            if (errors is not null)
            {
                db.ChangeTracker.Clear();
                return Result<BrandingSettings>.Invalid(errors);
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return Result<BrandingSettings>.Ok(await GetSettingsAsync(cancellationToken));
            }
            catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception) && attempt < Attempts)
            {
                db.ChangeTracker.Clear();
            }
        }
    }
}
