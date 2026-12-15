namespace Nexus.Domain.Common;

/// <summary>
/// Marks an entity that belongs to exactly one tenant. Every such entity is filtered by
/// <c>TenantId</c> in every query and stamped with the current tenant on insert.
/// </summary>
public interface ITenantOwned
{
    Guid TenantId { get; set; }
}
