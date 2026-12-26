using EduCore.Domain.PlatformBilling;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class CentreSubscriptionConfiguration : IEntityTypeConfiguration<CentreSubscription>
{
    public void Configure(EntityTypeBuilder<CentreSubscription> builder)
    {
        builder.ToTable("CentreSubscriptions", t =>
        {
            t.HasCheckConstraint("CK_CentreSubscriptions_Price", $"[PricePiasters] >= 0 AND [PricePiasters] <= {CentreSubscription.MaxPricePiasters}");
            t.HasCheckConstraint("CK_CentreSubscriptions_Period", "[EndsOn] >= [StartsOn]");
        });

        builder.Property(s => s.Notes).HasMaxLength(CentreSubscription.NotesMaxLength);
        builder.Property(s => s.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(s => s.UpdatedAtUtc).HasColumnType("datetime2(0)");

        // Billing history stays: a centre or plan with periods cannot be deleted.
        builder.HasOne(s => s.Centre).WithMany().HasForeignKey(s => s.CentreId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(s => s.Plan).WithMany().HasForeignKey(s => s.PlanId).OnDelete(DeleteBehavior.Restrict);

        // A centre's periods in order, and the periods ending soon across centres.
        builder.HasIndex(s => new { s.CentreId, s.StartsOn });
        builder.HasIndex(s => s.EndsOn);
    }
}

internal sealed class CentrePaymentConfiguration : IEntityTypeConfiguration<CentrePayment>
{
    public void Configure(EntityTypeBuilder<CentrePayment> builder)
    {
        builder.ToTable("CentrePayments", t =>
        {
            t.HasCheckConstraint("CK_CentrePayments_Amount", "[AmountPiasters] > 0");
            t.HasCheckConstraint("CK_CentrePayments_Method", "[Method] BETWEEN 1 AND 5");
        });

        builder.Property(p => p.Reference).HasMaxLength(CentrePayment.ReferenceMaxLength);
        builder.Property(p => p.Notes).HasMaxLength(CentrePayment.NotesMaxLength);
        builder.Property(p => p.RecordedByName).HasMaxLength(CentrePayment.RecordedByNameMaxLength).IsRequired();
        builder.Property(p => p.CreatedAtUtc).HasColumnType("datetime2(0)");

        builder.HasOne(p => p.Centre).WithMany().HasForeignKey(p => p.CentreId).OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(p => new { p.CentreId, p.PaidOn });
        builder.HasIndex(p => p.PaidOn);
    }
}

internal sealed class PlatformBillingSettingsConfiguration : IEntityTypeConfiguration<PlatformBillingSettings>
{
    public void Configure(EntityTypeBuilder<PlatformBillingSettings> builder)
    {
        builder.ToTable("PlatformBillingSettings", t => t.HasCheckConstraint("CK_PlatformBillingSettings_Single", $"[Id] = {PlatformBillingSettings.SingleId}"));
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.IssuerName).HasMaxLength(PlatformBillingSettings.IssuerNameMaxLength);
        builder.Property(s => s.ReminderTemplate).HasMaxLength(PlatformBillingSettings.ReminderTemplateMaxLength);
        builder.Property(s => s.UpdatedAtUtc).HasColumnType("datetime2(0)");
    }
}
