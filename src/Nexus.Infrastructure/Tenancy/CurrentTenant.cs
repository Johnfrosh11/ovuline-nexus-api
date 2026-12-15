using Nexus.Application.Abstractions;

namespace Nexus.Infrastructure.Tenancy;

/// <summary>Scoped holder of the tenant for one request or one background job.</summary>
public sealed class CurrentTenant : ICurrentTenant, ITenantContextSetter
{
    public Guid? TenantId { get; private set; }

    public Guid RequireTenantId() =>
        TenantId ?? throw new InvalidOperationException("No tenant is set for this operation.");

    public void SetTenant(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
        {
            throw new ArgumentException("Tenant id is empty.", nameof(tenantId));
        }

        // A scope belongs to one tenant for its whole life.
        if (TenantId is { } existing && existing != tenantId)
        {
            throw new InvalidOperationException("This scope already belongs to another tenant.");
        }

        TenantId = tenantId;
    }
}
