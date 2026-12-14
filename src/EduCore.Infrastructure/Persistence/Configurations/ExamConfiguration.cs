using EduCore.Domain.Exams;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class ExamConfiguration : IEntityTypeConfiguration<Exam>
{
    public void Configure(EntityTypeBuilder<Exam> builder)
    {
        builder.ConfigureTenantTable("Exams");
        builder.Property(e => e.Title).HasMaxLength(Exam.TitleMaxLength);
        builder.Property(e => e.MaxScore).HasPrecision(6, 2);
        builder.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(e => e.UpdatedAtUtc).HasColumnType("datetime2(0)");

        builder.HasOne(e => e.Group).WithMany()
            .HasForeignKey(e => new { e.CentreId, e.GroupId })
            .HasPrincipalKey(g => new { g.CentreId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.CentreId, e.GroupId, e.HeldOn });
        builder.HasIndex(e => new { e.CentreId, e.HeldOn });
        builder.ToTable(t => t.HasCheckConstraint("CK_Exams_MaxScore", "[MaxScore] > 0 AND [MaxScore] <= 1000"));
    }
}

internal sealed class ExamResultConfiguration : IEntityTypeConfiguration<ExamResult>
{
    public void Configure(EntityTypeBuilder<ExamResult> builder)
    {
        builder.ConfigureTenantTable("ExamResults");
        builder.Property(r => r.Score).HasPrecision(6, 2);

        builder.HasOne(r => r.Exam).WithMany(e => e.Results)
            .HasForeignKey(r => new { r.CentreId, r.ExamId })
            .HasPrincipalKey(e => new { e.CentreId, e.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.Student).WithMany()
            .HasForeignKey(r => new { r.CentreId, r.StudentId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.CentreId, r.ExamId, r.StudentId }).IsUnique();
        builder.HasIndex(r => new { r.CentreId, r.StudentId });
        builder.ToTable(t => t.HasCheckConstraint(
            "CK_ExamResults_Score",
            "([IsAbsent] = 1 AND [Score] IS NULL) OR ([IsAbsent] = 0 AND [Score] IS NOT NULL AND [Score] >= 0)"));
    }
}
