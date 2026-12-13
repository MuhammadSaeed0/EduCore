using EduCore.Domain.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class AuditConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.ToTable("AuditEntries");
        builder.Property(e => e.ActorName).HasMaxLength(AuditEntry.ActorNameMaxLength).IsRequired();
        builder.Property(e => e.Action).HasMaxLength(AuditEntry.ActionMaxLength).IsUnicode(false).IsRequired();
        builder.Property(e => e.EntityType).HasMaxLength(AuditEntry.EntityTypeMaxLength).IsUnicode(false).IsRequired();
        builder.Property(e => e.EntityRef).HasMaxLength(AuditEntry.EntityRefMaxLength);
        builder.Property(e => e.Details).HasMaxLength(AuditEntry.DetailsMaxLength);
        builder.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(0)");

        // Entries outlive nothing: a centre with a trail cannot be deleted (centres are never deleted).
        builder.HasOne(e => e.Centre).WithMany().HasForeignKey(e => e.CentreId).OnDelete(DeleteBehavior.Restrict);

        // A centre's trail, newest first.
        builder.HasIndex(e => new { e.CentreId, e.Id }, "IX_AuditEntries_CentreId_Id").IsDescending(false, true);
    }
}
