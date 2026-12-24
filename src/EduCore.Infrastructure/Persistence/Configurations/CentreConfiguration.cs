using EduCore.Domain.Centres;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class CentreConfiguration : IEntityTypeConfiguration<Centre>
{
    public void Configure(EntityTypeBuilder<Centre> builder)
    {
        builder.ToTable("Centres");

        builder.Property(c => c.Slug).HasMaxLength(Centre.SlugMaxLength).IsRequired();
        builder.Property(c => c.Name).HasMaxLength(Centre.NameMaxLength).IsRequired();
        builder.Property(c => c.Phone).HasMaxLength(Centre.PhoneMaxLength);
        builder.Property(c => c.Address).HasMaxLength(Centre.AddressMaxLength);
        builder.Property(c => c.ReminderTemplate).HasMaxLength(Centre.ReminderTemplateMaxLength);
        builder.Property(c => c.Currency).HasMaxLength(Centre.CurrencyLength).IsFixedLength().IsRequired();
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(c => c.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(c => c.UpdatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(c => c.ReminderTemplateReviewedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(c => c.SetupChecklistHiddenAtUtc).HasColumnType("datetime2(0)");

        builder.HasIndex(c => c.Slug).IsUnique();

        builder.HasMany(c => c.Domains)
            .WithOne(d => d.Centre)
            .HasForeignKey(d => d.CentreId)
            .OnDelete(DeleteBehavior.Restrict);

        CentrePlanMapping.ConfigurePlan(builder);
    }
}
