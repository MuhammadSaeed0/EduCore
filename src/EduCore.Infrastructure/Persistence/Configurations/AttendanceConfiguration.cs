using EduCore.Domain.Attendance;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class GroupSessionConfiguration : IEntityTypeConfiguration<GroupSession>
{
    public void Configure(EntityTypeBuilder<GroupSession> builder)
    {
        builder.ConfigureTenantTable("GroupSessions");
        builder.Property(s => s.Notes).HasMaxLength(GroupSession.NotesMaxLength);
        builder.Property(s => s.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(s => s.UpdatedAtUtc).HasColumnType("datetime2(0)");

        builder.HasOne(s => s.Group).WithMany()
            .HasForeignKey(s => new { s.CentreId, s.GroupId })
            .HasPrincipalKey(g => new { g.CentreId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // One session per group per day.
        builder.HasIndex(s => new { s.CentreId, s.GroupId, s.Date }).IsUnique();
    }
}

internal sealed class AttendanceRecordConfiguration : IEntityTypeConfiguration<AttendanceRecord>
{
    public void Configure(EntityTypeBuilder<AttendanceRecord> builder)
    {
        builder.ConfigureTenantTable("AttendanceRecords");
        builder.Property(r => r.Status).HasConversion<byte>();

        builder.HasOne(r => r.Session).WithMany(s => s.Records)
            .HasForeignKey(r => new { r.CentreId, r.SessionId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.Student).WithMany()
            .HasForeignKey(r => new { r.CentreId, r.StudentId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.CentreId, r.SessionId, r.StudentId }).IsUnique();
        builder.HasIndex(r => new { r.CentreId, r.StudentId });
        builder.ToTable(t => t.HasCheckConstraint("CK_AttendanceRecords_Status", "[Status] IN (1, 2, 3)"));
    }
}
