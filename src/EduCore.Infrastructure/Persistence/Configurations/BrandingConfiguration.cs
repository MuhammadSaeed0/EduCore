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
        builder.Property(b => b.PrimaryColor).HasMaxLength(CentreBranding.ColorLength).IsUnicode(false).IsFixedLength();
        builder.Property(b => b.Layout).HasConversion<byte>();
        builder.Property(b => b.Density).HasConversion<byte>();
        builder.Property(b => b.LoginStyle).HasConversion<byte>();
        builder.Property(b => b.ReceiptFooter).HasMaxLength(CentreBranding.ReceiptFooterMaxLength);
        foreach (var color in new[] { "PrimaryHoverColor", "AccentColor", "TextColor", "MutedTextColor", "PageColor", "CardColor", "BorderColor" })
        {
            builder.Property<string?>(color).HasMaxLength(CentreBranding.ColorLength).IsUnicode(false).IsFixedLength();
        }

        builder.Property(b => b.Font).HasConversion<byte>();
        builder.Property(b => b.Shadow).HasConversion<byte>();
        builder.Property(b => b.AllowedThemes).HasMaxLength(CentreBranding.AllowedThemesMaxLength).IsUnicode(false);
        builder.Property(b => b.DefaultTheme).HasMaxLength(CentreBranding.ThemeIdMaxLength).IsUnicode(false);
        builder.Property(b => b.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(b => b.UpdatedAtUtc).HasColumnType("datetime2(0)");
        builder.ToTable(t => t.HasCheckConstraint("CK_CentreBrandings_PrimaryColor", "[PrimaryColor] IS NULL OR [PrimaryColor] LIKE '#[0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f]'"));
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
