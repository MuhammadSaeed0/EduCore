using EduCore.Domain.Students;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class ReportLinkConfiguration : IEntityTypeConfiguration<ReportLink>
{
    public void Configure(EntityTypeBuilder<ReportLink> builder)
    {
        builder.ConfigureTenantTable("ReportLinks");
        builder.Property(l => l.TokenHash).HasColumnType("binary(32)").IsRequired();
        builder.Property(l => l.CreatedByName).HasMaxLength(ReportLink.UserNameMaxLength).IsRequired();
        builder.Property(l => l.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(l => l.ExpiresAtUtc).HasColumnType("datetime2(0)");
        builder.Property(l => l.RevokedAtUtc).HasColumnType("datetime2(0)");

        builder.HasOne(l => l.Student).WithMany()
            .HasForeignKey(l => new { l.CentreId, l.StudentId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(l => new { l.CentreId, l.TokenHash }).IsUnique();
        builder.HasIndex(l => new { l.CentreId, l.StudentId });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ReportLinks_Month", "DATEPART(day, [Month]) = 1");
            t.HasCheckConstraint("CK_ReportLinks_Expires", "[ExpiresAtUtc] > [CreatedAtUtc]");
        });
    }
}
