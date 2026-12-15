using Nexus.Domain.Common;

namespace Nexus.Domain.Billing;

// Billing tables exist from Phase 1 so the schema is stable; the endpoints and
// Paystack integration arrive in Phase 2.

public enum BillingInterval
{
    Monthly,
    Yearly,
}

public class Plan : Entity
{
    public required string Name { get; set; }
    public string? PaystackPlanCode { get; set; }
    public decimal PriceNgn { get; set; }
    public BillingInterval Interval { get; set; }
    public int MaxPlatforms { get; set; }
    public int MaxPostsPerMonth { get; set; }
    public int StorageLimitMb { get; set; }
}

public enum SubscriptionStatus
{
    Active,
    PastDue,
    Cancelled,
}

public class Subscription : TenantEntity
{
    public Guid PlanId { get; set; }
    public string? PaystackSubscriptionCode { get; set; }
    public SubscriptionStatus Status { get; set; }
    public DateTimeOffset CurrentPeriodEnd { get; set; }
}

public enum PaymentStatus
{
    Pending,
    Succeeded,
    Failed,
}

public class Payment : TenantEntity
{
    public required string Reference { get; set; }
    public decimal AmountNgn { get; set; }
    public PaymentStatus Status { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
}
