using EduCore.Domain.Students;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class WaitingEntryConfiguration : IEntityTypeConfiguration<WaitingEntry>
{
    public void Configure(EntityTypeBuilder<WaitingEntry> builder)
    {
        builder.ConfigureTenantTable("WaitingEntries");
        builder.Property(w => w.Note).HasMaxLength(WaitingEntry.NoteMaxLength);
        builder.Property(w => w.CreatedByName).HasMaxLength(WaitingEntry.UserNameMaxLength).IsRequired();
        builder.Property(w => w.CreatedAtUtc).HasColumnType("datetime2(0)");

        // Composite keys: the group and the student must belong to the entry's own centre.
        builder.HasOne(w => w.Group).WithMany()
            .HasForeignKey(w => new { w.CentreId, w.GroupId })
            .HasPrincipalKey(g => new { g.CentreId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(w => w.Student).WithMany()
            .HasForeignKey(w => new { w.CentreId, w.StudentId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // A student waits for a group once.
        builder.HasIndex(w => new { w.CentreId, w.GroupId, w.StudentId }).IsUnique();
    }
}
