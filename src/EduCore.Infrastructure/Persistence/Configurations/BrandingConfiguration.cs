using EduCore.Domain.Branding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class CentreBrandingConfiguration : IEntityTypeConfiguration<CentreBranding>
{
    public void Configure(EntityTypeBuilder<CentreBranding> builder)
    {
        builder.ConfigureTenantTable("CentreBrandings");
        builder.HasIndex(b => b.CentreId).IsUnique();
        BrandingLookColumns.Configure(builder, "CentreBrandings");
    }
}

internal sealed class PlatformBrandingConfiguration : IEntityTypeConfiguration<PlatformBranding>
{
    public void Configure(EntityTypeBuilder<PlatformBranding> builder)
    {
        builder.ToTable("PlatformBrandings", t => t.HasCheckConstraint("CK_PlatformBrandings_Single", $"[Id] = {PlatformBranding.SingleId}"));
        builder.Property(b => b.Id).ValueGeneratedNever();
        BrandingLookColumns.Configure(builder, "PlatformBrandings");
    }
}

/// <summary>The columns of a look, the same for a centre and for the platform.</summary>
internal static class BrandingLookColumns
{
    public static void Configure<T>(EntityTypeBuilder<T> builder, string table)
        where T : BrandingLook
    {
        builder.Property(b => b.PrimaryColor).HasMaxLength(BrandingLook.ColorLength).IsUnicode(false).IsFixedLength();
        builder.Property(b => b.Layout).HasConversion<byte>();
        builder.Property(b => b.Density).HasConversion<byte>();
        builder.Property(b => b.LoginStyle).HasConversion<byte>();
        builder.Property(b => b.ReceiptFooter).HasMaxLength(BrandingLook.ReceiptFooterMaxLength);
        foreach (var color in new[] { "PrimaryHoverColor", "AccentColor", "TextColor", "MutedTextColor", "PageColor", "CardColor", "BorderColor" })
        {
            builder.Property<string?>(color).HasMaxLength(BrandingLook.ColorLength).IsUnicode(false).IsFixedLength();
        }

        builder.Property(b => b.Font).HasConversion<byte>();
        builder.Property(b => b.Shadow).HasConversion<byte>();
        builder.Property(b => b.AllowedThemes).HasMaxLength(BrandingLook.AllowedThemesMaxLength).IsUnicode(false);
        builder.Property(b => b.DefaultTheme).HasMaxLength(BrandingLook.ThemeIdMaxLength).IsUnicode(false);
        builder.Property(b => b.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(b => b.UpdatedAtUtc).HasColumnType("datetime2(0)");
        builder.ToTable(t => t.HasCheckConstraint($"CK_{table}_PrimaryColor", "[PrimaryColor] IS NULL OR [PrimaryColor] LIKE '#[0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f]'"));
    }
}

internal sealed class CentreImageConfiguration : IEntityTypeConfiguration<CentreImage>
{
    public void Configure(EntityTypeBuilder<CentreImage> builder)
    {
        builder.ConfigureTenantTable("CentreImages");
        builder.HasIndex(i => new { i.CentreId, i.Kind }).IsUnique();
        builder.Property(i => i.Kind).HasConversion<byte>();
        builder.Property(i => i.ContentType).HasMaxLength(CentreImage.ContentTypeMaxLength).IsUnicode(false).IsRequired();
        builder.Property(i => i.Data).IsRequired();
        builder.ToTable(t => t.HasCheckConstraint("CK_CentreImages_Size", $"DATALENGTH([Data]) <= {CentreImage.LoginImageMaxBytes}"));
    }
}

internal sealed class PlatformImageConfiguration : IEntityTypeConfiguration<PlatformImage>
{
    public void Configure(EntityTypeBuilder<PlatformImage> builder)
    {
        builder.ToTable("PlatformImages", t => t.HasCheckConstraint("CK_PlatformImages_Size", $"DATALENGTH([Data]) <= {BrandingImage.LoginImageMaxBytes}"));
        builder.HasIndex(i => i.Kind).IsUnique();
        builder.Property(i => i.Kind).HasConversion<byte>();
        builder.Property(i => i.ContentType).HasMaxLength(BrandingImage.ContentTypeMaxLength).IsUnicode(false).IsRequired();
        builder.Property(i => i.Data).IsRequired();
    }
}
