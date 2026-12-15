using Nexus.Domain.Common;

namespace Nexus.Domain.Tenants;

public enum TenantStatus
{
    Active,
    Grace,
    Suspended,
}

public enum SocialProvider
{
    Zernio,
    Outstand,
}

/// <summary>A client of the platform. Platform-level: not filtered by tenant.</summary>
public class Tenant : Entity
{
    public required string Name { get; set; }

    /// <summary>Lower-case slug; the tenant's default host is <c>{Slug}.{PlatformRootDomain}</c>.</summary>
    public required string Slug { get; set; }

    /// <summary>Optional custom domain such as <c>ovulinenexus.com</c>, stored lower-case without <c>www.</c>.</summary>
    public string? CustomDomain { get; set; }

    public required string ThemeId { get; set; }
    public Guid? PlanId { get; set; }
    public TenantStatus Status { get; set; } = TenantStatus.Active;
    public SocialProvider Provider { get; set; } = SocialProvider.Zernio;

    /// <summary>The provider's profile id for this tenant; encrypted at rest.</summary>
    public string? ProviderProfileKey { get; set; }

    /// <summary>Address the public contact form sends to.</summary>
    public string? ContactEmail { get; set; }

    /// <summary>Brand settings as JSON: colours, logo asset, contact details, social links.</summary>
    public string BrandingJson { get; set; } = "{}";

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
