using EduCore.Domain.Attendance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class SessionChangeConfiguration : IEntityTypeConfiguration<SessionChange>
{
    public void Configure(EntityTypeBuilder<SessionChange> builder)
    {
        builder.ConfigureTenantTable("SessionChanges");
        builder.Property(c => c.Kind).HasConversion<byte>();
        builder.Property(c => c.Reason).HasMaxLength(SessionChange.ReasonMaxLength);
        builder.Property(c => c.StartTime).HasColumnType("time(0)");
        builder.Property(c => c.EndTime).HasColumnType("time(0)");
        builder.Property(c => c.CreatedByName).HasMaxLength(SessionChange.UserNameMaxLength).IsRequired();
        builder.Property(c => c.CreatedAtUtc).HasColumnType("datetime2(0)");

        builder.HasOne(c => c.Group).WithMany()
            .HasForeignKey(c => new { c.CentreId, c.GroupId })
            .HasPrincipalKey(g => new { g.CentreId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // At most one cancellation and one make-up per group and day.
        builder.HasIndex(c => new { c.CentreId, c.GroupId, c.Date, c.Kind }).IsUnique();
        builder.HasIndex(c => new { c.CentreId, c.Date });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_SessionChanges_Kind", "[Kind] IN (1, 2)");
            t.HasCheckConstraint(
                "CK_SessionChanges_Times",
                "([Kind] = 1 AND [StartTime] IS NULL AND [EndTime] IS NULL AND [ReplacesDate] IS NULL AND [Reason] IS NOT NULL) OR " +
                "([Kind] = 2 AND [StartTime] IS NOT NULL AND [EndTime] IS NOT NULL AND [EndTime] > [StartTime])");
        });
    }
}
