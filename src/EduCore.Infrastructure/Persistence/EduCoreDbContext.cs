using EduCore.Domain.Centres;
using Microsoft.EntityFrameworkCore;

namespace EduCore.Infrastructure.Persistence;

public class EduCoreDbContext(DbContextOptions<EduCoreDbContext> options) : DbContext(options)
{
    public DbSet<Centre> Centres => Set<Centre>();

    public DbSet<CentreDomain> CentreDomains => Set<CentreDomain>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(EduCoreDbContext).Assembly);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        StampTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        StampTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void StampTimestamps()
    {
        var now = DateTime.UtcNow;

        foreach (var entry in ChangeTracker.Entries<Centre>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAtUtc = now;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAtUtc = now;
            }
        }

        foreach (var entry in ChangeTracker.Entries<CentreDomain>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                entry.Entity.HostName = CentreDomain.Normalize(entry.Entity.HostName);
            }

            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAtUtc = now;
            }
        }
    }
}
