namespace EduCore.Infrastructure.Tenancy;

/// <summary>
/// The tenant of the current request. Populated once by the tenant resolution middleware
/// from the request host; never from client-supplied identifiers.
/// </summary>
public interface ITenantContext
{
    /// <summary>True when a centre was resolved for this request.</summary>
    bool IsResolved { get; }

    /// <summary>The resolved centre. Throws when no tenant was resolved.</summary>
    TenantInfo Tenant { get; }

    /// <summary>The resolved centre id. Throws when no tenant was resolved.</summary>
    int CentreId { get; }
}

/// <summary>Write side of the tenant context, used only by the resolution middleware.</summary>
public interface ITenantContextSetter
{
    void SetTenant(TenantInfo tenant);
}

internal sealed class TenantContext : ITenantContext, ITenantContextSetter
{
    private TenantInfo? _tenant;

    public bool IsResolved => _tenant is not null;

    public TenantInfo Tenant => _tenant
        ?? throw new InvalidOperationException("No tenant has been resolved for this request.");

    public int CentreId => Tenant.CentreId;

    public void SetTenant(TenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        if (_tenant is not null)
        {
            throw new InvalidOperationException("The tenant for this request has already been set.");
        }

        _tenant = tenant;
    }
}
