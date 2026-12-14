using EduCore.Domain.Payroll;
using EduCore.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class GroupPayRuleConfiguration : IEntityTypeConfiguration<GroupPayRule>
{
    public void Configure(EntityTypeBuilder<GroupPayRule> builder)
    {
        builder.ConfigureTenantTable("GroupPayRules");
        builder.Property(r => r.Kind).HasConversion<byte>();
        builder.Property(r => r.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(r => r.UpdatedAtUtc).HasColumnType("datetime2(0)");

        builder.HasOne(r => r.Group).WithMany()
            .HasForeignKey(r => new { r.CentreId, r.GroupId })
            .HasPrincipalKey(g => new { g.CentreId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // One row per group and starting month.
        builder.HasIndex(r => new { r.CentreId, r.GroupId, r.EffectiveFrom }).IsUnique();

        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "CK_GroupPayRules_Value",
                $"([Kind] = 1 AND [PercentBasisPoints] BETWEEN 0 AND {GroupPayRule.MaxPercentBasisPoints} AND [AmountPiasters] IS NULL) OR " +
                $"([Kind] IN (2, 3) AND [AmountPiasters] BETWEEN 0 AND {GroupPayRule.MaxAmountPiasters} AND [PercentBasisPoints] IS NULL) OR " +
                "([Kind] IS NULL AND [AmountPiasters] IS NULL AND [PercentBasisPoints] IS NULL)");
            t.HasCheckConstraint("CK_GroupPayRules_From", "DATEPART(day, [EffectiveFrom]) = 1");
        });
    }
}

internal sealed class TeacherPayoutConfiguration : IEntityTypeConfiguration<TeacherPayout>
{
    public void Configure(EntityTypeBuilder<TeacherPayout> builder)
    {
        builder.ConfigureTenantTable("TeacherPayouts");
        builder.Property(p => p.Notes).HasMaxLength(TeacherPayout.NotesMaxLength);
        builder.Property(p => p.RecordedByName).HasMaxLength(TeacherPayout.UserNameMaxLength).IsRequired();
        builder.Property(p => p.VoidedByName).HasMaxLength(TeacherPayout.UserNameMaxLength);
        builder.Property(p => p.VoidReason).HasMaxLength(TeacherPayout.VoidReasonMaxLength);
        builder.Property(p => p.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(p => p.VoidedAtUtc).HasColumnType("datetime2(0)");
        builder.Ignore(p => p.IsVoided);

        builder.HasOne(p => p.Teacher).WithMany()
            .HasForeignKey(p => new { p.CentreId, p.TeacherId })
            .HasPrincipalKey(t => new { t.CentreId, t.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(p => p.RecordedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(p => p.VoidedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => new { p.CentreId, p.Number }).IsUnique();
        builder.HasIndex(p => new { p.CentreId, p.Month, p.TeacherId });
        builder.HasIndex(p => new { p.CentreId, p.PaidOn });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_TeacherPayouts_Number", "[Number] > 0");
            t.HasCheckConstraint("CK_TeacherPayouts_Month", "DATEPART(day, [Month]) = 1");
            t.HasCheckConstraint("CK_TeacherPayouts_Amount", $"[AmountPiasters] > 0 AND [AmountPiasters] <= {TeacherPayout.MaxAmountPiasters}");
            t.HasCheckConstraint(
                "CK_TeacherPayouts_Void",
                "([VoidedAtUtc] IS NULL AND [VoidedByUserId] IS NULL AND [VoidReason] IS NULL) OR " +
                "([VoidedAtUtc] IS NOT NULL AND [VoidedByUserId] IS NOT NULL AND [VoidReason] IS NOT NULL)");
        });
    }
}
