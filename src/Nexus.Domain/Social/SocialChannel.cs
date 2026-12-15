using Nexus.Domain.Common;

namespace Nexus.Domain.Social;

/// <summary>One row per platform per tenant. All start disabled.</summary>
public class SocialChannel : TenantEntity
{
    public SocialPlatform Platform { get; set; }
    public bool IsEnabled { get; set; }
    public bool IsLinked { get; set; }

    /// <summary>The provider's account id for this connection.</summary>
    public string? ExternalAccountId { get; set; }

    /// <summary>Username or page name, shown in the hub.</summary>
    public string? AccountName { get; set; }

    public DateTimeOffset? LinkedAt { get; set; }
}
