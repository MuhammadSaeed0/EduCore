using EduCore.Domain.Centres;

namespace EduCore.Infrastructure.Tenancy;

/// <summary>
/// The host names that serve platform administration. They can never be registered to a centre.
/// </summary>
public sealed class PlatformHosts
{
    private readonly HashSet<string> _hosts;

    public PlatformHosts(IEnumerable<string> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        _hosts = hosts.Select(CentreDomain.Normalize).Where(h => h.Length > 0).ToHashSet(StringComparer.Ordinal);
    }

    public bool Contains(string host) => _hosts.Contains(CentreDomain.Normalize(host ?? ""));
}
