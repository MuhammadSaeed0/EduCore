using EduCore.Domain.Centres;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

internal sealed class CentreDomainConfiguration : IEntityTypeConfiguration<CentreDomain>
{
    public void Configure(EntityTypeBuilder<CentreDomain> builder)
    {
        builder.ToTable("CentreDomains", t =>
            // Binary collation: the default collation is case-insensitive, so a plain
            // comparison would always be true and accept upper-case host names.
            t.HasCheckConstraint(
                "CK_CentreDomains_HostName_Lowercase",
                "[HostName] = LOWER([HostName]) COLLATE Latin1_General_BIN2"));

        builder.Property(d => d.HostName).HasMaxLength(CentreDomain.HostNameMaxLength).IsUnicode(false).IsRequired();
        builder.Property(d => d.CreatedAtUtc).HasColumnType("datetime2(0)");

        // A host name maps to exactly one centre.
        builder.HasIndex(d => d.HostName).IsUnique();

        // Supports foreign-key lookups and listing a centre's domains.
        builder.HasIndex(d => d.CentreId, "IX_CentreDomains_CentreId");

        // At most one primary (canonical) domain per centre.
        builder.HasIndex(d => d.CentreId, "IX_CentreDomains_CentreId_Primary")
            .IsUnique()
            .HasFilter("[IsPrimary] = 1");
    }
}
