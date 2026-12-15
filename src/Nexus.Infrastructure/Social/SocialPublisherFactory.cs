using Microsoft.Extensions.DependencyInjection;
using Nexus.Application.Social;
using Nexus.Domain.Tenants;

namespace Nexus.Infrastructure.Social;

/// <summary>Picks the adapter from the tenant's provider column (scope doc: "Provider per tenant").</summary>
public sealed class SocialPublisherFactory(IServiceProvider services) : ISocialPublisherFactory
{
    public ISocialPublisher For(Tenant tenant) =>
        services.GetKeyedService<ISocialPublisher>(tenant.Provider)
        ?? throw new NotSupportedException($"No adapter is registered for {tenant.Provider} yet.");
}
