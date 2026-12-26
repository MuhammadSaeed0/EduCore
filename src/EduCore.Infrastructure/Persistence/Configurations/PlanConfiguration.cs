using EduCore.Domain.Centres;
using EduCore.Domain.Plans;
using EduCore.Infrastructure.Features;
using EduCore.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    public void Configure(EntityTypeBuilder<Plan> builder)
    {
        builder.ToTable("Plans");
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.Code).HasMaxLength(Plan.CodeMaxLength).IsRequired();
        builder.Property(p => p.Name).HasMaxLength(Plan.NameMaxLength).IsRequired();
        builder.HasIndex(p => p.Code).IsUnique();

        builder.HasData(
            new Plan { Id = Plan.BasicId, Code = "basic", Name = "Basic" },
            new Plan { Id = Plan.FullId, Code = "full", Name = "Full" },
            new Plan { Id = Plan.StandardId, Code = "standard", Name = "Standard" });
    }
}

internal sealed class PlanFeatureConfiguration : IEntityTypeConfiguration<PlanFeature>
{
    public void Configure(EntityTypeBuilder<PlanFeature> builder)
    {
        builder.ToTable("PlanFeatures");
        builder.HasKey(f => new { f.PlanId, f.FeatureKey });
        builder.Property(f => f.FeatureKey).HasMaxLength(PlanFeature.KeyMaxLength);
        builder.HasOne(f => f.Plan)
            .WithMany(p => p.Features)
            .HasForeignKey(f => f.PlanId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasData(FeatureKeys.All.SelectMany(feature =>
            PlansWith(feature.Tier).Select(planId => new PlanFeature { PlanId = planId, FeatureKey = feature.Key })));
    }

    /// <summary>Each plan holds everything the smaller ones do.</summary>
    private static int[] PlansWith(FeatureTier tier) => tier switch
    {
        FeatureTier.Basic => [Plan.BasicId, Plan.StandardId, Plan.FullId],
        FeatureTier.Standard => [Plan.StandardId, Plan.FullId],
        _ => [Plan.FullId],
    };
}

internal sealed class CentreFeatureConfiguration : IEntityTypeConfiguration<CentreFeature>
{
    public void Configure(EntityTypeBuilder<CentreFeature> builder)
    {
        builder.ConfigureTenantTable("CentreFeatures");
        builder.Property(f => f.FeatureKey).HasMaxLength(PlanFeature.KeyMaxLength).IsRequired();
        builder.Property(f => f.UpdatedAtUtc).HasColumnType("datetime2(0)");
        builder.HasIndex(f => new { f.CentreId, f.FeatureKey }).IsUnique();
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(f => f.UpdatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal static class CentrePlanMapping
{
    public static void ConfigurePlan(EntityTypeBuilder<Centre> builder)
    {
        builder.HasOne(c => c.Plan)
            .WithMany()
            .HasForeignKey(c => c.PlanId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(c => c.PlanId).HasDefaultValue(Plan.BasicId);
    }
}

internal sealed class CentreLimitConfiguration : IEntityTypeConfiguration<Domain.Limits.CentreLimit>
{
    public void Configure(EntityTypeBuilder<Domain.Limits.CentreLimit> builder)
    {
        builder.ConfigureTenantTable("CentreLimits");
        builder.Property(l => l.Key).HasMaxLength(Domain.Limits.CentreLimit.KeyMaxLength).IsUnicode(false).IsRequired();
        builder.Property(l => l.UpdatedAtUtc).HasColumnType("datetime2(0)");
        builder.HasIndex(l => new { l.CentreId, l.Key }).IsUnique();
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(l => l.UpdatedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
