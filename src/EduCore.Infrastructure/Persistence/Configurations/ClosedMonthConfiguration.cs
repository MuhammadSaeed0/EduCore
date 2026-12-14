using EduCore.Domain.Billing;
using EduCore.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class ClosedMonthConfiguration : IEntityTypeConfiguration<ClosedMonth>
{
    public void Configure(EntityTypeBuilder<ClosedMonth> builder)
    {
        builder.ConfigureTenantTable("ClosedMonths");
        builder.Property(m => m.ClosedByName).HasMaxLength(ClosedMonth.UserNameMaxLength).IsRequired();
        builder.Property(m => m.CreatedAtUtc).HasColumnType("datetime2(0)");

        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(m => m.ClosedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(m => new { m.CentreId, m.Month }).IsUnique();

        builder.ToTable(t => t.HasCheckConstraint("CK_ClosedMonths_Month", "DATEPART(day, [Month]) = 1"));
    }
}
