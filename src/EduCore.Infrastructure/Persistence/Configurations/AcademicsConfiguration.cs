using EduCore.Domain.Academics;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class GradeConfiguration : IEntityTypeConfiguration<Grade>
{
    public void Configure(EntityTypeBuilder<Grade> builder)
    {
        builder.ConfigureTenantTable("Grades");
        builder.Property(g => g.Name).HasMaxLength(Grade.NameMaxLength).IsRequired();
        builder.Property(g => g.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.HasIndex(g => new { g.CentreId, g.Name }).IsUnique();
    }
}

internal sealed class SubjectConfiguration : IEntityTypeConfiguration<Subject>
{
    public void Configure(EntityTypeBuilder<Subject> builder)
    {
        builder.ConfigureTenantTable("Subjects");
        builder.Property(s => s.Name).HasMaxLength(Subject.NameMaxLength).IsRequired();
        builder.Property(s => s.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.HasIndex(s => new { s.CentreId, s.Name }).IsUnique();
    }
}

internal sealed class TeacherConfiguration : IEntityTypeConfiguration<Teacher>
{
    public void Configure(EntityTypeBuilder<Teacher> builder)
    {
        builder.ConfigureTenantTable("Teachers");
        builder.Property(t => t.FullName).HasMaxLength(Teacher.FullNameMaxLength).IsRequired();
        builder.Property(t => t.Phone).HasMaxLength(Teacher.PhoneMaxLength).IsUnicode(false);
        builder.Property(t => t.Notes).HasMaxLength(Teacher.NotesMaxLength);
        builder.Property(t => t.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(t => t.UpdatedAtUtc).HasColumnType("datetime2(0)");
        builder.HasIndex(t => new { t.CentreId, t.FullName });
    }
}

internal sealed class GroupConfiguration : IEntityTypeConfiguration<Group>
{
    public void Configure(EntityTypeBuilder<Group> builder)
    {
        builder.ConfigureTenantTable("Groups");
        builder.HasIndex(g => new { g.CentreId, g.Number }).IsUnique();
        builder.Property(g => g.Name).HasMaxLength(Group.NameMaxLength).IsRequired();
        builder.Property(g => g.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(g => g.UpdatedAtUtc).HasColumnType("datetime2(0)");
        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "CK_Groups_MonthlyFee",
                $"[MonthlyFeePiasters] >= 0 AND [MonthlyFeePiasters] <= {Group.MaxMonthlyFeePiasters}");
            t.HasCheckConstraint("CK_Groups_Capacity", $"[Capacity] BETWEEN 1 AND {Group.MaxCapacity}");
        });

        // Composite keys: the subject, grade and teacher must belong to the group's own centre.
        builder.HasOne(g => g.Subject).WithMany()
            .HasForeignKey(g => new { g.CentreId, g.SubjectId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(g => g.Grade).WithMany()
            .HasForeignKey(g => new { g.CentreId, g.GradeId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(g => g.Teacher).WithMany()
            .HasForeignKey(g => new { g.CentreId, g.TeacherId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(g => g.Schedules).WithOne()
            .HasForeignKey(s => new { s.CentreId, s.GroupId })
            .HasPrincipalKey(g => new { g.CentreId, g.Id })
            .OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class GroupScheduleConfiguration : IEntityTypeConfiguration<GroupSchedule>
{
    public void Configure(EntityTypeBuilder<GroupSchedule> builder)
    {
        builder.ConfigureTenantTable("GroupSchedules");
        builder.Property(s => s.Day).HasConversion<byte>();
        builder.Property(s => s.StartTime).HasColumnType("time(0)");
        builder.Property(s => s.EndTime).HasColumnType("time(0)");
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_GroupSchedules_Day", "[Day] BETWEEN 0 AND 6");
            t.HasCheckConstraint("CK_GroupSchedules_Times", "[EndTime] > [StartTime]");
        });
    }
}
