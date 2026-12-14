using EduCore.Domain.Expenses;
using EduCore.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class ExpenseConfiguration : IEntityTypeConfiguration<Expense>
{
    public void Configure(EntityTypeBuilder<Expense> builder)
    {
        builder.ConfigureTenantTable("Expenses");
        builder.Property(e => e.Category).HasConversion<byte>();
        builder.Property(e => e.Description).HasMaxLength(Expense.DescriptionMaxLength).IsRequired();
        builder.Property(e => e.RecordedByName).HasMaxLength(Expense.UserNameMaxLength).IsRequired();
        builder.Property(e => e.VoidedByName).HasMaxLength(Expense.UserNameMaxLength);
        builder.Property(e => e.VoidReason).HasMaxLength(Expense.VoidReasonMaxLength);
        builder.Property(e => e.CreatedAtUtc).HasColumnType("datetime2(0)");
        builder.Property(e => e.VoidedAtUtc).HasColumnType("datetime2(0)");
        builder.Ignore(e => e.IsVoided);

        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(e => e.RecordedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<ApplicationUser>().WithMany()
            .HasForeignKey(e => e.VoidedByUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(e => new { e.CentreId, e.Number }).IsUnique();
        builder.HasIndex(e => new { e.CentreId, e.SpentOn });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Expenses_Amount", $"[AmountPiasters] > 0 AND [AmountPiasters] <= {Expense.MaxAmountPiasters}");
            t.HasCheckConstraint("CK_Expenses_Number", "[Number] > 0");
            t.HasCheckConstraint("CK_Expenses_Category", "[Category] IN (1, 2, 3, 4, 5, 6, 99)");
            t.HasCheckConstraint(
                "CK_Expenses_Void",
                "([VoidedAtUtc] IS NULL AND [VoidedByUserId] IS NULL AND [VoidReason] IS NULL) OR " +
                "([VoidedAtUtc] IS NOT NULL AND [VoidedByUserId] IS NOT NULL AND [VoidReason] IS NOT NULL)");
        });
    }
}
