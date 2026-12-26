using EduCore.Domain.Alerts;
using EduCore.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class AlertDismissalConfiguration : IEntityTypeConfiguration<AlertDismissal>
{
    public void Configure(EntityTypeBuilder<AlertDismissal> builder)
    {
        builder.ConfigureTenantTable("AlertDismissals");
        builder.Property(d => d.Kind).HasMaxLength(AlertDismissal.KindMaxLength).IsUnicode(false).IsRequired();
        builder.Property(d => d.Members).IsUnicode(false).IsRequired();

        // Only a person's own view: it goes with their account and never keeps it from being deleted.
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(d => d.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(d => new { d.CentreId, d.UserId, d.Kind }).IsUnique();
    }
}
