namespace EduCore.Infrastructure.Tenancy;

/// <summary>
/// What the current request's host resolved to: a centre, the platform administration
/// site, or nothing. Populated once by the resolution middleware from the request host;
/// never from client-supplied identifiers.
/// </summary>
public interface ITenantContext
{
    /// <summary>True when a centre was resolved for this request.</summary>
    bool IsResolved { get; }

    /// <summary>True when the request arrived on a platform administration host.</summary>
    bool IsPlatform { get; }

    /// <summary>The resolved centre. Throws when no centre was resolved.</summary>
    TenantInfo Tenant { get; }

    /// <summary>The resolved centre id. Throws when no centre was resolved.</summary>
    int CentreId { get; }
}

/// <summary>Write side of the tenant context, used only by the resolution middleware.</summary>
public interface ITenantContextSetter
{
    void SetTenant(TenantInfo tenant);

    void SetPlatform();
}

internal sealed class TenantContext : ITenantContext, ITenantContextSetter
{
    private TenantInfo? _tenant;
    private bool _platform;

    public bool IsResolved => _tenant is not null;

    public bool IsPlatform => _platform;

    public TenantInfo Tenant => _tenant
        ?? throw new InvalidOperationException("No tenant has been resolved for this request.");

    public int CentreId => Tenant.CentreId;

    public void SetTenant(TenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        EnsureUnset();
        _tenant = tenant;
    }

    public void SetPlatform()
    {
        EnsureUnset();
        _platform = true;
    }

    private void EnsureUnset()
    {
        if (_tenant is not null || _platform)
        {
            throw new InvalidOperationException("The tenant for this request has already been set.");
        }
    }
}
