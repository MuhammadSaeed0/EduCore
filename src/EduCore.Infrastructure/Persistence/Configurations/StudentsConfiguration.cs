using EduCore.Domain.Students;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class StudentConfiguration : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> builder)
    {
        builder.ConfigureTenantTable("Students");
        builder.Property(s => s.FullName).HasMaxLength(Student.FullNameMaxLength).IsRequired();
        builder.Property(s => s.Phone).HasMaxLength(Student.PhoneMaxLength).IsUnicode(false);
        builder.Property(s => s.GuardianName).HasMaxLength(Student.GuardianNameMaxLength);
        builder.Property(s => s.GuardianPhone).HasMaxLength(Student.PhoneMaxLength).IsUnicode(false);
        builder.Property(s => s.GuardianRelation).HasMaxLength(Student.GuardianRelationMaxLength);
        builder.Property(s => s.School).HasMaxLength(Student.SchoolMaxLength);
        builder.Property(s => s.Notes).HasMaxLength(Student.NotesMaxLength);
        builder.Property(s => s.CardCode).HasMaxLength(Student.CardCodeLength).IsUnicode(false);
        builder.Property(s => s.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(s => s.UpdatedAtUtc).HasColumnType("datetime2(0)");

        builder.HasOne(s => s.Grade).WithMany()
            .HasForeignKey(s => new { s.CentreId, s.GradeId })
            .HasPrincipalKey(g => new { g.CentreId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(s => new { s.CentreId, s.FullName });
        builder.HasIndex(s => new { s.CentreId, s.Phone }).HasFilter("[Phone] IS NOT NULL");
        builder.HasIndex(s => new { s.CentreId, s.GuardianPhone }).HasFilter("[GuardianPhone] IS NOT NULL");
        builder.HasIndex(s => new { s.CentreId, s.CardCode }).IsUnique().HasFilter("[CardCode] IS NOT NULL");
    }
}

internal sealed class EnrollmentConfiguration : IEntityTypeConfiguration<Enrollment>
{
    public void Configure(EntityTypeBuilder<Enrollment> builder)
    {
        builder.ConfigureTenantTable("Enrollments");
        builder.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(0)");

        // Both the student and the group must belong to the enrollment's centre.
        builder.HasOne(e => e.Student).WithMany(s => s.Enrollments)
            .HasForeignKey(e => new { e.CentreId, e.StudentId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(e => e.Group).WithMany()
            .HasForeignKey(e => new { e.CentreId, e.GroupId })
            .HasPrincipalKey(g => new { g.CentreId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // Plain index for the student's full history (the filtered index below covers active rows only).
        builder.HasIndex(e => new { e.CentreId, e.StudentId }, "IX_Enrollments_CentreId_StudentId");

        // A student can be in a group only once at a time; ended enrollments stay as history.
        builder.HasIndex(e => new { e.CentreId, e.StudentId, e.GroupId })
            .IsUnique()
            .HasFilter("[LeftOn] IS NULL")
            .HasDatabaseName("IX_Enrollments_Active");
        builder.ToTable(t => t.HasCheckConstraint("CK_Enrollments_Dates", "[LeftOn] IS NULL OR [LeftOn] >= [EnrolledOn]"));
    }
}
