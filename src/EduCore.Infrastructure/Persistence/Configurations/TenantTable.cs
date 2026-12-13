using EduCore.Domain.Centres;
using EduCore.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace EduCore.Infrastructure.Persistence.Configurations;

/// <summary>Shared mapping for tables owned by a centre.</summary>
internal static class TenantTable
{
    /// <summary>
    /// Maps the table, its foreign key to Centres and an alternate key (CentreId, Id).
    /// The alternate key is what other tables reference, so the database itself refuses
    /// a row that points at a row of another centre.
    /// </summary>
    public static EntityTypeBuilder<T> ConfigureTenantTable<T>(this EntityTypeBuilder<T> builder, string table)
        where T : class, ITenantEntity
    {
        builder.ToTable(table);
        builder.HasAlternateKey(nameof(ITenantEntity.CentreId), "Id").HasName($"AK_{table}_CentreId_Id");
        builder.HasOne<Centre>()
            .WithMany()
            .HasForeignKey(e => e.CentreId)
            .OnDelete(DeleteBehavior.Restrict);
        return builder;
    }
}
