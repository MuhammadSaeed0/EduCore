using EduCore.Domain.Branding;
using EduCore.Infrastructure.Auditing;
using EduCore.Infrastructure.Common;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Branding;

/// <summary>What the client applies: the effective look of the centre (defaults filled in, advanced
/// choices dropped while advanced branding is off). Colours are null for the default colours.
/// Designs: only the default while the theme_switcher feature is off.</summary>
public sealed record BrandingView(
    BrandingPalette? Palette,
    BrandingLayout Layout,
    BrandingDensity Density,
    LoginStyle LoginStyle,
    int? LogoVersion,
    int? LoginImageVersion,
    string? ReceiptFooter,
    BrandingTokens Tokens,
    BrandingThemeChoice Themes);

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
    BrandingView Effective,
    BrandingTokens Tokens,
    BrandingThemeChoice Themes,
    bool ThemeSwitcherEnabled,
    bool HasAppIcons,
    bool LookEnabled);

public sealed record StoredImage(string ContentType, byte[] Data, int Version);

/// <summary>The logo drawn as a square app icon in each size a phone asks for (PNG).</summary>
public sealed record AppIconsInput(byte[]? Icon180, byte[]? Icon192, byte[]? Icon512);

/// <summary>What the site looks like once installed on a phone.</summary>
/// <param name="PageColor">The page's own background, or null for the design's.</param>
/// <param name="IconVersion">Of the icons drawn from the logo; null while there are none.</param>
public sealed record AppLook(BrandingPalette? Palette, string? PageColor, int? IconVersion);

/// <summary>How to reach the centre, as printed on receipts.</summary>
public sealed record CentreContact(string? Phone, string? Address);

/// <summary>Service keys for <see cref="BrandingService"/>.</summary>
public static class BrandingKeys
{
    /// <summary>The platform site's own look (<see cref="BrandingService.ForPlatform"/>).</summary>
    public const string Platform = "platform";
}

/// <summary>
/// The look of the request's centre. Every centre has a logo and a receipt footer; colours, fonts,
/// shape and design need the centre look feature, and the top navigation layout and the sign-in
/// picture need the advanced branding feature. Choices outside a feature are kept but not applied while it is off, like features on a plan
/// change. Platform admins use this service through a scope bound to the centre.
/// <para>
/// <see cref="ForPlatform"/> gives the same service over the platform site's own look instead,
/// stored in its own tables: the same sections and rules, every choice available, and no centre
/// reads or writes it.
/// </para>
/// </summary>
public sealed class BrandingService
{
    private const int Attempts = 2;

    /// <summary>The app icons: the size each must have, and the field it is sent in.</summary>
    private static readonly (CentreImageKind Kind, int Size, string Field)[] AppIcons =
    [
        (CentreImageKind.AppIcon180, 180, "icon180"),
        (CentreImageKind.AppIcon192, 192, "icon192"),
        (CentreImageKind.AppIcon512, 512, "icon512"),
    ];

    private static readonly CentreImageKind[] AppIconKinds = [.. AppIcons.Select(i => i.Kind)];

    private readonly EduCoreDbContext db;
    private readonly FeatureService features;
    private readonly AuditLog audit;
    private readonly bool platform;

    public BrandingService(EduCoreDbContext db, FeatureService features, AuditLog audit)
        : this(db, features, audit, platform: false)
    {
    }

    private BrandingService(EduCoreDbContext db, FeatureService features, AuditLog audit, bool platform)
    {
        this.db = db;
        this.features = features;
        this.audit = audit;
        this.platform = platform;
    }

    /// <summary>The platform site's look, kept apart from every centre's.</summary>
    public static BrandingService ForPlatform(EduCoreDbContext db, FeatureService features, AuditLog audit) =>
        new(db, features, audit, platform: true);

    /// <summary>Whether a feature applies: on the platform site every choice is available.</summary>
    private async Task<bool> EnabledAsync(string key, CancellationToken cancellationToken) =>
        platform || await features.IsEnabledAsync(key, cancellationToken);

    private async Task<BrandingLook?> StoredAsync(CancellationToken cancellationToken) =>
        platform
            ? await db.PlatformBrandings.AsNoTracking().FirstOrDefaultAsync(cancellationToken)
            : await db.CentreBrandings.AsNoTracking().FirstOrDefaultAsync(cancellationToken);

    private BrandingLook Blank() => platform ? new PlatformBranding() : new CentreBranding();

    private async Task<BrandingImage?> ImageRowAsync(CentreImageKind kind, CancellationToken cancellationToken) =>
        platform
            ? await db.PlatformImages.FirstOrDefaultAsync(i => i.Kind == kind, cancellationToken)
            : await db.CentreImages.FirstOrDefaultAsync(i => i.Kind == kind, cancellationToken);

    private async Task<List<BrandingImage>> AppIconRowsAsync(CancellationToken cancellationToken) =>
        platform
            ? [.. await db.PlatformImages.Where(i => AppIconKinds.Contains(i.Kind)).ToListAsync(cancellationToken)]
            : [.. await db.CentreImages.Where(i => AppIconKinds.Contains(i.Kind)).ToListAsync(cancellationToken)];

    private async Task<bool> HasAppIconsAsync(CancellationToken cancellationToken) =>
        AppIconKinds.Length == (platform
            ? await db.PlatformImages.CountAsync(i => AppIconKinds.Contains(i.Kind), cancellationToken)
            : await db.CentreImages.CountAsync(i => AppIconKinds.Contains(i.Kind), cancellationToken));

    /// <summary>The look of the installed app, for its manifest and icons.</summary>
    public async Task<AppLook> GetAppLookAsync(CancellationToken cancellationToken = default)
    {
        var branding = Shown(await StoredAsync(cancellationToken) ?? Blank(), await EnabledAsync(FeatureKeys.CentreLook, cancellationToken));
        return new AppLook(
            branding.PrimaryColor is { } color ? BrandingColors.Palette(color) : null,
            branding.PageColor,
            branding.LogoVersion is { } version && await HasAppIconsAsync(cancellationToken) ? version : null);
    }

    public async Task<BrandingView> GetViewAsync(CancellationToken cancellationToken = default)
    {
        var branding = await StoredAsync(cancellationToken) ?? Blank();
        return Effective(
            Shown(branding, await EnabledAsync(FeatureKeys.CentreLook, cancellationToken)),
            await EnabledAsync(FeatureKeys.AdvancedBranding, cancellationToken),
            await EnabledAsync(FeatureKeys.ThemeSwitcher, cancellationToken));
    }

    public async Task<BrandingSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        var branding = await StoredAsync(cancellationToken) ?? Blank();
        var advanced = await EnabledAsync(FeatureKeys.AdvancedBranding, cancellationToken);
        var switcher = await EnabledAsync(FeatureKeys.ThemeSwitcher, cancellationToken);
        var look = await EnabledAsync(FeatureKeys.CentreLook, cancellationToken);
        return new BrandingSettings(
            branding.PrimaryColor,
            branding.Layout,
            branding.Density,
            branding.LoginStyle,
            branding.ReceiptFooter,
            branding.LogoVersion is not null,
            branding.LoginImageVersion is not null,
            advanced,
            Effective(Shown(branding, look), advanced, switcher),
            BrandingTokens.From(branding),
            BrandingThemeChoice.Stored(branding),
            switcher,
            branding.LogoVersion is not null && await HasAppIconsAsync(cancellationToken),
            look);
    }

    /// <summary>
    /// Saves the sections present in <paramref name="input"/>; the others keep what is stored.
    /// In the designs section platform admins (<paramref name="byPlatform"/>) set the designs the
    /// centre may use and the one it opens in; a manager picks that one among the allowed designs.
    /// </summary>
    public async Task<Result<BrandingSettings>> UpdateAsync(BrandingInput input, bool byPlatform = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        var advanced = await EnabledAsync(FeatureKeys.AdvancedBranding, cancellationToken);
        if (!await EnabledAsync(FeatureKeys.CentreLook, cancellationToken))
        {
            foreach (var (given, field) in new[]
            {
                (input.Colors is not null, "colors"),
                (input.TextColors is not null, "textColors"),
                (input.Fonts is not null, "fonts"),
                (input.Shape is not null, "shape"),
                (input.Themes is not null, "themes"),
            })
            {
                if (given)
                {
                    errors.Add(field, ErrorCodes.NotInPlan);
                }
            }

            if (errors.Any)
            {
                return Result<BrandingSettings>.Invalid(errors);
            }
        }

        (BrandingLayout Layout, LoginStyle LoginStyle, string? Footer)? general = null;
        if (input.General is { } g)
        {
            var layout = g.Layout ?? BrandingLayout.Sidebar;
            var loginStyle = g.LoginStyle ?? LoginStyle.Plain;
            CheckDefined(layout, "layout", errors);
            CheckDefined(loginStyle, "loginStyle", errors);
            var footer = Input.OptionalText(g.ReceiptFooter, BrandingLook.ReceiptFooterMaxLength, "receiptFooter", errors);
            if (!advanced && layout == BrandingLayout.TopNav)
            {
                errors.Add("layout", ErrorCodes.NotInPlan);
            }

            if (!advanced && loginStyle == LoginStyle.Image)
            {
                errors.Add("loginStyle", ErrorCodes.NotInPlan);
            }

            general = (layout, loginStyle, footer);
        }

        (string? Primary, string? Hover, string? Accent)? colors = null;
        if (input.Colors is { } c)
        {
            colors = Section(errors, e => BrandingRules.Colors(c, e));
        }

        var textColorsGiven = input.TextColors is not null;
        TextColorsInput? textColors = null;
        if (input.TextColors is { } t)
        {
            textColors = Section(errors, e => BrandingRules.TextColors(t, e));
        }

        if (input.Fonts is { } f)
        {
            Section(errors, e => { BrandingRules.Fonts(f, e); return 0; });
        }

        if (input.Shape is { } sh)
        {
            Section(errors, e => { BrandingRules.Shape(sh, e); return 0; });
        }

        BrandingThemeChoice? themes = null;
        string? picked = null;
        if (input.Themes is { } th)
        {
            if (byPlatform)
            {
                themes = Section(errors, e => BrandingRules.Themes(th, e));
            }
            else
            {
                picked = Section(errors, e => BrandingRules.ChosenTheme(th, e));
            }
        }

        if (errors.Any)
        {
            return Result<BrandingSettings>.Invalid(errors);
        }

        return await ChangeAsync(branding =>
        {
            var changed = new Dictionary<string, object?>();

            // The platform may have narrowed the list since the manager's page loaded.
            var stored = BrandingThemeChoice.Stored(branding);
            if (picked is not null && !stored.Allowed.Contains(picked, StringComparer.Ordinal))
            {
                return new ValidationErrors().Add("defaultTheme", ErrorCodes.NotAllowed);
            }

            if (general is { } gen)
            {
                if (gen.LoginStyle == LoginStyle.Image && branding.LoginImageVersion is null)
                {
                    return new ValidationErrors().Add("loginStyle", ErrorCodes.MissingImage);
                }

                branding.Layout = gen.Layout;
                branding.LoginStyle = gen.LoginStyle;
                branding.ReceiptFooter = gen.Footer;
                changed["General"] = new { Layout = gen.Layout.ToString(), LoginStyle = gen.LoginStyle.ToString(), ReceiptFooter = gen.Footer };
            }

            if (colors is { } col)
            {
                branding.PrimaryColor = col.Primary;
                branding.PrimaryHoverColor = col.Hover;
                branding.AccentColor = col.Accent;
                changed["Colors"] = new { PrimaryColor = col.Primary, PrimaryHoverColor = col.Hover, AccentColor = col.Accent };
            }

            if (textColorsGiven)
            {
                branding.TextColor = textColors?.TextColor;
                branding.MutedTextColor = textColors?.MutedTextColor;
                branding.PageColor = textColors?.PageColor;
                branding.CardColor = textColors?.CardColor;
                branding.BorderColor = textColors?.BorderColor;
                changed["TextColors"] = textColors;
            }

            if (input.Fonts is { } fonts)
            {
                branding.Font = fonts.Font;
                branding.FontSize = fonts.FontSize;
                branding.LineHeight = fonts.LineHeight;
                changed["Fonts"] = new { Font = fonts.Font?.ToString(), fonts.FontSize, fonts.LineHeight };
            }

            if (input.Shape is { } shape)
            {
                branding.Radius = shape.Radius;
                branding.Density = shape.Density ?? BrandingDensity.Comfortable;
                branding.Shadow = shape.Shadow;
                changed["Shape"] = new { shape.Radius, Density = branding.Density.ToString(), Shadow = shape.Shadow?.ToString() };
            }

            if (themes is { } choice)
            {
                branding.AllowedThemes = string.Join(',', choice.Allowed);
                branding.DefaultTheme = choice.Default;
                changed["Themes"] = choice;
            }

            if (picked is not null)
            {
                // The list stays as the platform left it (none stored: every design).
                branding.DefaultTheme = picked;
                changed["Themes"] = stored with { Default = picked };
            }

            if (changed.Count > 0)
            {
                audit.Record(AuditActions.BrandingSet, "branding", null, changed);
            }

            return null;
        }, cancellationToken);
    }

    /// <summary>Runs one section's checks on its own error list, then adds what it found.</summary>
    private static T Section<T>(ValidationErrors errors, Func<ValidationErrors, T> check)
    {
        var own = new ValidationErrors();
        var result = check(own);
        foreach (var (field, codes) in own.ToDictionary())
        {
            foreach (var code in codes)
            {
                errors.Add(field, code);
            }
        }

        return result;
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

        if (kind == CentreImageKind.LoginImage && !await EnabledAsync(FeatureKeys.AdvancedBranding, cancellationToken))
        {
            return Result<BrandingSettings>.Invalid("file", ErrorCodes.NotInPlan);
        }

        return await ChangeAsync(async branding =>
        {
            var image = await ImageRowAsync(kind, cancellationToken);
            if (image is null)
            {
                image = platform ? new PlatformImage { Kind = kind } : new CentreImage { Kind = kind };
                db.Add(image);
            }

            image.ContentType = contentType;
            image.Data = data;
            if (kind == CentreImageKind.Logo)
            {
                branding.LogoVersion = NextVersion(branding.LogoVersion);
                db.RemoveRange(await AppIconRowsAsync(cancellationToken));
            }
            else
            {
                branding.LoginImageVersion = NextVersion(branding.LoginImageVersion);
            }

            audit.Record(kind == CentreImageKind.Logo ? AuditActions.LogoSet : AuditActions.LoginImageSet, "image", null,
                new { ContentType = contentType, Bytes = data.Length });
            return null;
        }, cancellationToken);
    }

    /// <summary>
    /// Stores the app icons drawn from the logo of <paramref name="logoVersion"/>. The browser draws
    /// them, since the server has no picture library; here each is checked to be a PNG of its size.
    /// Refused when the logo has changed since. Not in the audit log: they only follow the logo,
    /// whose own change is there.
    /// </summary>
    public async Task<Result<BrandingSettings>> SetAppIconsAsync(int logoVersion, AppIconsInput input, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        byte[]?[] sent = [input.Icon180, input.Icon192, input.Icon512];
        var errors = new ValidationErrors();
        foreach (var ((_, size, field), data) in AppIcons.Zip(sent))
        {
            if (data is null || data.Length == 0)
            {
                errors.Add(field, ErrorCodes.Required);
            }
            else if (data.Length > BrandingImage.AppIconMaxBytes)
            {
                errors.Add(field, ErrorCodes.TooLarge);
            }
            else if (ImageFormats.PngSize(data) != (size, size))
            {
                errors.Add(field, ErrorCodes.InvalidImage);
            }
        }

        if (errors.Any)
        {
            return Result<BrandingSettings>.Invalid(errors);
        }

        for (var attempt = 1; ; attempt++)
        {
            if ((await StoredAsync(cancellationToken))?.LogoVersion != logoVersion)
            {
                return Result<BrandingSettings>.Conflict("logo", ErrorCodes.Busy);
            }

            var rows = await AppIconRowsAsync(cancellationToken);
            foreach (var ((kind, _, _), data) in AppIcons.Zip(sent))
            {
                var row = rows.Find(r => r.Kind == kind);
                if (row is null)
                {
                    row = platform ? new PlatformImage { Kind = kind } : new CentreImage { Kind = kind };
                    db.Add(row);
                }

                row.ContentType = "image/png";
                row.Data = data!;
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return Result<BrandingSettings>.Ok(await GetSettingsAsync(cancellationToken));
            }
            catch (DbUpdateException exception) when (DbErrors.IsUniqueViolation(exception) && attempt < Attempts)
            {
                // Another tab sent the same icons first.
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>The app icon of the given size, or null while there are none.</summary>
    public async Task<StoredImage?> GetAppIconAsync(int size, CancellationToken cancellationToken = default)
    {
        var kind = Array.Find(AppIcons, i => i.Size == size).Kind;
        if (kind == default || (await StoredAsync(cancellationToken))?.LogoVersion is not { } version)
        {
            return null;
        }

        return await ReadImageAsync(kind, version, cancellationToken);
    }

    /// <summary>Removes the logo or sign-in picture. Removing the sign-in picture also drops the picture style.</summary>
    public Task<Result<BrandingSettings>> RemoveImageAsync(CentreImageKind kind, CancellationToken cancellationToken = default) =>
        ChangeAsync(async branding =>
        {
            var image = await ImageRowAsync(kind, cancellationToken);
            if (image is null)
            {
                return null;
            }

            db.Remove(image);
            if (kind == CentreImageKind.Logo)
            {
                branding.LogoVersion = null;
                db.RemoveRange(await AppIconRowsAsync(cancellationToken));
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
        return version is null ? null : await ReadImageAsync(kind, version.Value, cancellationToken);
    }

    private async Task<StoredImage?> ReadImageAsync(CentreImageKind kind, int version, CancellationToken cancellationToken)
    {
        var images = platform ? db.PlatformImages.AsNoTracking().Cast<BrandingImage>() : db.CentreImages.AsNoTracking();
        var image = await images
            .Where(i => i.Kind == kind)
            .Select(i => new { i.ContentType, i.Data })
            .FirstOrDefaultAsync(cancellationToken);
        return image is null ? null : new StoredImage(image.ContentType, image.Data, version);
    }

    public async Task<CentreContact> ContactAsync(int centreId, CancellationToken cancellationToken = default) =>
        await db.Centres.AsNoTracking()
            .Where(c => c.Id == centreId)
            .Select(c => new CentreContact(c.Phone, c.Address))
            .FirstOrDefaultAsync(cancellationToken) ?? new CentreContact(null, null);

    /// <summary>
    /// A picture's next version. Browsers keep each version for a year, so none is used twice: the
    /// first one after a removal, when the old number is gone, starts from the time in seconds.
    /// </summary>
    private static int NextVersion(int? current) =>
        current + 1 ?? (int)(DateTime.UtcNow - new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;

    public static int MaxBytes(CentreImageKind kind) => kind switch
    {
        CentreImageKind.Logo => BrandingImage.LogoMaxBytes,
        CentreImageKind.LoginImage => BrandingImage.LoginImageMaxBytes,
        _ => BrandingImage.AppIconMaxBytes,
    };

    private static BrandingView Effective(BrandingLook branding, bool advanced, bool switcher)
    {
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
            branding.ReceiptFooter,
            BrandingTokens.From(branding),
            Themes(branding, switcher));
    }

    /// <summary>The stored look as it applies: only the parts every centre has while the centre look is off.</summary>
    private static BrandingLook Shown(BrandingLook stored, bool look) => look ? stored : new CentreBranding
    {
        Layout = stored.Layout,
        LoginStyle = stored.LoginStyle,
        ReceiptFooter = stored.ReceiptFooter,
        LogoVersion = stored.LogoVersion,
        LoginImageVersion = stored.LoginImageVersion,
        AllowedThemes = BrandingThemes.Default,
    };

    /// <summary>The designs the centre sees: the stored list while the switcher is on, else only the default.</summary>
    private static BrandingThemeChoice Themes(BrandingLook branding, bool switcher)
    {
        var stored = BrandingThemeChoice.Stored(branding);
        return switcher ? stored : new BrandingThemeChoice([stored.Default], stored.Default);
    }

    private static void CheckDefined<T>(T value, string field, ValidationErrors errors)
        where T : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            errors.Add(field, ErrorCodes.OutOfRange);
        }
    }

    private Task<Result<BrandingSettings>> ChangeAsync(Func<BrandingLook, ValidationErrors?> change, CancellationToken cancellationToken) =>
        ChangeAsync(branding => Task.FromResult(change(branding)), cancellationToken);

    /// <summary>Loads (or starts) the centre's branding row, applies the change and saves. Two first
    /// saves racing to create the row trip the unique index; the loser runs again on the new row.</summary>
    private async Task<Result<BrandingSettings>> ChangeAsync(Func<BrandingLook, Task<ValidationErrors?>> change, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            BrandingLook? branding = platform
                ? await db.PlatformBrandings.FirstOrDefaultAsync(cancellationToken)
                : await db.CentreBrandings.FirstOrDefaultAsync(cancellationToken);
            if (branding is null)
            {
                branding = Blank();
                db.Add(branding);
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
