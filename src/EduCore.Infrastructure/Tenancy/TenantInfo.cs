using EduCore.Domain.Centres;

namespace EduCore.Infrastructure.Tenancy;

/// <summary>
/// Snapshot of the centre resolved for the current request host.
/// </summary>
/// <param name="CentreId">The resolved centre. Source of truth for tenant scoping.</param>
/// <param name="Slug">Centre slug.</param>
/// <param name="Name">Centre display name.</param>
/// <param name="Currency">ISO 4217 currency code.</param>
/// <param name="Status">Centre status at resolution time.</param>
/// <param name="HostName">The normalised host the request arrived on.</param>
/// <param name="PrimaryHostName">The centre's canonical host, if one is set.</param>
public sealed record TenantInfo(
    int CentreId,
    string Slug,
    string Name,
    string Currency,
    CentreStatus Status,
    string HostName,
    string? PrimaryHostName)
{
    public bool IsActive => Status == CentreStatus.Active;
}
