using EduCore.Domain.Billing;
using EduCore.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class MonthlyChargeConfiguration : IEntityTypeConfiguration<MonthlyCharge>
{
    public void Configure(EntityTypeBuilder<MonthlyCharge> builder)
    {
        builder.ConfigureTenantTable("MonthlyCharges");
        builder.Property(c => c.DiscountReason).HasMaxLength(MonthlyCharge.DiscountReasonMaxLength);
        builder.Property(c => c.Version).IsRowVersion();
        builder.Property(c => c.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(c => c.UpdatedAtUtc).HasColumnType("datetime2(0)");
        builder.Ignore(c => c.NetPiasters);
        builder.Ignore(c => c.RemainingPiasters);

        builder.HasOne(c => c.Student).WithMany()
            .HasForeignKey(c => new { c.CentreId, c.StudentId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(c => c.Group).WithMany()
            .HasForeignKey(c => new { c.CentreId, c.GroupId })
            .HasPrincipalKey(g => new { g.CentreId, g.Id })
            .OnDelete(DeleteBehavior.Restrict);

        // One charge per student, group and month.
        builder.HasIndex(c => new { c.CentreId, c.StudentId, c.GroupId, c.Month }).IsUnique();
        builder.HasIndex(c => new { c.CentreId, c.Month, c.GroupId });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MonthlyCharges_Month", "DATEPART(day, [Month]) = 1");
            t.HasCheckConstraint("CK_MonthlyCharges_Amount", "[AmountPiasters] >= 0");
            t.HasCheckConstraint("CK_MonthlyCharges_Discount", "[DiscountPiasters] >= 0 AND [DiscountPiasters] <= [AmountPiasters]");
            // Never paid beyond what is owed, whatever the application does.
            t.HasCheckConstraint("CK_MonthlyCharges_Paid", "[PaidPiasters] >= 0 AND [PaidPiasters] <= [AmountPiasters] - [DiscountPiasters]");
        });
    }
}

internal sealed class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        builder.ConfigureTenantTable("Payments");
        builder.Property(p => p.Notes).HasMaxLength(Payment.NotesMaxLength);
        builder.Property(p => p.Reference).HasMaxLength(Payment.ReferenceMaxLength);
        builder.Property(p => p.RecordedByName).HasMaxLength(Payment.UserNameMaxLength).IsRequired();
        builder.Property(p => p.VoidedByName).HasMaxLength(Payment.UserNameMaxLength);
        builder.Property(p => p.VoidReason).HasMaxLength(Payment.VoidReasonMaxLength);
        builder.Property(p => p.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(p => p.VoidedAtUtc).HasColumnType("datetime2(0)");
        builder.Ignore(p => p.IsVoided);

        builder.HasOne(p => p.Student).WithMany()
            .HasForeignKey(p => new { p.CentreId, p.StudentId })
            .HasPrincipalKey(s => new { s.CentreId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(p => p.RecordedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(p => p.VoidedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => new { p.CentreId, p.ReceiptNumber }).IsUnique();
        builder.HasIndex(p => new { p.CentreId, p.PaidOn });
        builder.HasIndex(p => new { p.CentreId, p.StudentId });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Payments_Amount", "[AmountPiasters] > 0");
            t.HasCheckConstraint("CK_Payments_Receipt", "[ReceiptNumber] > 0");
            t.HasCheckConstraint("CK_Payments_Method", "[Method] BETWEEN 1 AND 5");
            t.HasCheckConstraint(
                "CK_Payments_Void",
                "([VoidedAtUtc] IS NULL AND [VoidedByUserId] IS NULL AND [VoidReason] IS NULL) OR " +
                "([VoidedAtUtc] IS NOT NULL AND [VoidedByUserId] IS NOT NULL AND [VoidReason] IS NOT NULL)");
        });
    }
}

internal sealed class PaymentAllocationConfiguration : IEntityTypeConfiguration<PaymentAllocation>
{
    public void Configure(EntityTypeBuilder<PaymentAllocation> builder)
    {
        builder.ConfigureTenantTable("PaymentAllocations");

        builder.HasOne(a => a.Payment).WithMany(p => p.Allocations)
            .HasForeignKey(a => new { a.CentreId, a.PaymentId })
            .HasPrincipalKey(p => new { p.CentreId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(a => a.Charge).WithMany()
            .HasForeignKey(a => new { a.CentreId, a.ChargeId })
            .HasPrincipalKey(c => new { c.CentreId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(a => new { a.CentreId, a.PaymentId, a.ChargeId }).IsUnique();
        builder.HasIndex(a => new { a.CentreId, a.ChargeId });
        builder.ToTable(t => t.HasCheckConstraint("CK_PaymentAllocations_Amount", "[AmountPiasters] > 0"));
    }
}

internal sealed class RefundConfiguration : IEntityTypeConfiguration<Refund>
{
    public void Configure(EntityTypeBuilder<Refund> builder)
    {
        builder.ConfigureTenantTable("Refunds");
        builder.Property(r => r.Reason).HasMaxLength(Refund.ReasonMaxLength).IsRequired();
        builder.Property(r => r.RecordedByName).HasMaxLength(Refund.UserNameMaxLength).IsRequired();
        builder.Property(r => r.CreatedAtUtc).HasColumnType("datetime2(0)");

        builder.HasOne(r => r.Payment).WithMany(p => p.Refunds)
            .HasForeignKey(r => new { r.CentreId, r.PaymentId })
            .HasPrincipalKey(p => new { p.CentreId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(r => r.Charge).WithMany()
            .HasForeignKey(r => new { r.CentreId, r.ChargeId })
            .HasPrincipalKey(c => new { c.CentreId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(r => r.RecordedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.CentreId, r.PaymentId });
        builder.HasIndex(r => new { r.CentreId, r.ChargeId });
        builder.HasIndex(r => new { r.CentreId, r.RefundedOn });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Refunds_Amount", "[AmountPiasters] > 0");
            t.HasCheckConstraint("CK_Refunds_Method", "[Method] BETWEEN 1 AND 5");
        });
    }
}
