using EduCore.Domain.Centres;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class CentreConfiguration : IEntityTypeConfiguration<Centre>
{
    public void Configure(EntityTypeBuilder<Centre> builder)
    {
        builder.ToTable("Centres", t => t.HasCheckConstraint(
            "CK_Centres_SiblingDiscount",
            "([SiblingDiscountKind] IS NULL AND [SiblingDiscountValue] IS NULL) OR " +
            "([SiblingDiscountKind] = 1 AND [SiblingDiscountValue] BETWEEN 1 AND 10000) OR " +
            "([SiblingDiscountKind] = 2 AND [SiblingDiscountValue] > 0)"));

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Centres_AlertAbsencesInARow", "[AlertAbsencesInARow] BETWEEN 2 AND 10");
            t.HasCheckConstraint("CK_Centres_AlertDueAfterDay", "[AlertDueAfterDay] BETWEEN 1 AND 28");
        });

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

        builder.Property(c => c.SiblingDiscountForAll).HasDefaultValue(false);
        builder.Property(c => c.IsEarlyCentre).HasDefaultValue(false);

        builder.HasIndex(c => c.Slug).IsUnique();

        builder.HasMany(c => c.Domains)
            .WithOne(d => d.Centre)
            .HasForeignKey(d => d.CentreId)
            .OnDelete(DeleteBehavior.Restrict);

        CentrePlanMapping.ConfigurePlan(builder);
    }
}
