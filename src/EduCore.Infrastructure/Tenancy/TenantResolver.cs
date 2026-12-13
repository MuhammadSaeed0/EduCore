using EduCore.Domain.Centres;
using EduCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace EduCore.Infrastructure.Tenancy;

public interface ITenantResolver
{
    /// <summary>Resolves the centre registered for a host, or null when the host is unknown.</summary>
    Task<TenantInfo?> ResolveAsync(string host, CancellationToken cancellationToken = default);

    /// <summary>Drops a cached result, e.g. after a domain or centre status change.</summary>
    void Invalidate(string host);
}

/// <summary>
/// Maps request hosts to centres using the CentreDomains table. Results (including misses)
/// are cached briefly so the lookup does not hit the database on every request.
/// The cache is size-bounded so random host headers cannot grow memory without limit.
/// </summary>
internal sealed class TenantResolver(IServiceScopeFactory scopeFactory) : ITenantResolver, IDisposable
{
    internal static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);
    private const int MaxCachedHosts = 10_000;

    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = MaxCachedHosts });

    public async Task<TenantInfo?> ResolveAsync(string host, CancellationToken cancellationToken = default)
    {
        var hostName = CentreDomain.Normalize(host ?? "");
        if (hostName.Length == 0 || hostName.Length > CentreDomain.HostNameMaxLength)
        {
            return null;
        }

        if (_cache.TryGetValue(hostName, out CacheEntry? cached) && cached is not null)
        {
            return cached.Tenant;
        }

        var tenant = await LoadAsync(hostName, cancellationToken);
        _cache.Set(hostName, new CacheEntry(tenant), new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = CacheDuration,
        });
        return tenant;
    }

    public void Invalidate(string host) => _cache.Remove(CentreDomain.Normalize(host ?? ""));

    public void Dispose() => _cache.Dispose();

    private async Task<TenantInfo?> LoadAsync(string hostName, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<EduCoreDbContext>();

        return await db.CentreDomains
            .AsNoTracking()
            .Where(d => d.HostName == hostName)
            .Select(d => new TenantInfo(
                d.CentreId,
                d.Centre!.Slug,
                d.Centre.Name,
                d.Centre.Currency,
                d.Centre.Status,
                d.HostName,
                d.Centre.Domains.Where(p => p.IsPrimary).Select(p => p.HostName).FirstOrDefault()))
            .FirstOrDefaultAsync(cancellationToken);
    }

    // Wrapper so a cached "unknown host" (null tenant) is distinguishable from a cache miss.
    private sealed record CacheEntry(TenantInfo? Tenant);
}
