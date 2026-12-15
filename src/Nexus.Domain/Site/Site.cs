using Nexus.Domain.Common;

namespace Nexus.Domain.Site;

/// <summary>Shared across tenants; defines its image slots and stock defaults.</summary>
public class Theme
{
    public required string Id { get; set; }
    public required string Name { get; set; }
    public string DefaultColoursJson { get; set; } = "{}";
    public string ImageSlotsJson { get; set; } = "[]";
}

/// <summary>One row per page section, e.g. (home, hero) or (about, story).</summary>
public class SiteContent : TenantEntity
{
    public required string PageKey { get; set; }
    public required string Section { get; set; }
    public string ContentJson { get; set; } = "{}";
    public Guid? MediaAssetId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Service : TenantEntity
{
    public required string Name { get; set; }
    public string Description { get; set; } = string.Empty;
    public Guid? MediaAssetId { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}
