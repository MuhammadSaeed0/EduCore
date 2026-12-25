using EduCore.Domain.Billing;
using EduCore.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class GuardianReminderConfiguration : IEntityTypeConfiguration<GuardianReminder>
{
    public void Configure(EntityTypeBuilder<GuardianReminder> builder)
    {
        builder.ConfigureTenantTable("GuardianReminders");
        builder.Property(r => r.Phone).HasMaxLength(GuardianReminder.PhoneMaxLength).IsUnicode(false).IsRequired();
        builder.Property(r => r.RecordedByName).HasMaxLength(GuardianReminder.UserNameMaxLength).IsRequired();
        builder.Property(r => r.CreatedAtUtc).HasColumnType("datetime2(0)");

        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(r => r.RecordedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        // A family may be reminded more than once in a month.
        builder.HasIndex(r => new { r.CentreId, r.Month, r.Phone });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_GuardianReminders_Month", "DATEPART(day, [Month]) = 1");
            t.HasCheckConstraint("CK_GuardianReminders_Amount", "[AmountPiasters] > 0");
        });
    }
}

internal sealed class GuardianReminderStudentConfiguration : IEntityTypeConfiguration<GuardianReminderStudent>
{
    public void Configure(EntityTypeBuilder<GuardianReminderStudent> builder)
    {
        builder.ConfigureTenantTable("GuardianReminderStudents");

        // Undoing a reminder takes its lines with it.
        builder.HasOne(s => s.Reminder).WithMany(r => r.Students)
            .HasForeignKey(s => new { s.CentreId, s.ReminderId })
            .HasPrincipalKey(r => new { r.CentreId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(s => s.Student).WithMany()
            .HasForeignKey(s => new { s.CentreId, s.StudentId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(s => new { s.CentreId, s.ReminderId, s.StudentId }).IsUnique();
    }
}
