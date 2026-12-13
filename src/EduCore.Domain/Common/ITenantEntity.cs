namespace EduCore.Domain.Common;

/// <summary>
/// Marks an entity that belongs to exactly one centre (tenant).
/// The owning centre is always set by the backend from the resolved tenant context,
/// never from client input.
/// </summary>
public interface ITenantEntity
{
    int CentreId { get; set; }
}
