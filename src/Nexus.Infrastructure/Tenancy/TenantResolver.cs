using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Nexus.Application.Abstractions;
using Nexus.Domain.Tenants;
using Nexus.Infrastructure.Persistence;

namespace Nexus.Infrastructure.Tenancy;

public sealed record ResolvedTenant(Guid Id, string Slug, TenantStatus Status);

public interface ITenantResolver
{
    /// <summary>Finds the tenant a request host belongs to: a custom domain or <c>{slug}.{root domain}</c>.</summary>
    Task<ResolvedTenant?> ResolveAsync(string? host, CancellationToken ct);

    /// <summary>Drops cached lookups, e.g. after a domain change.</summary>
    void Invalidate(string host);
}

public sealed class TenantResolver(NexusDbContext db, IMemoryCache cache, IOptions<PlatformOptions> options) : ITenantResolver
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(2);
    private readonly PlatformOptions _options = options.Value;

    public async Task<ResolvedTenant?> ResolveAsync(string? host, CancellationToken ct)
    {
        var normalized = Normalize(host);
        if (normalized is null)
        {
            return null;
        }

        return await cache.GetOrCreateAsync(CacheKey(normalized), async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = CacheFor;
            return await LookupAsync(normalized, ct);
        });
    }

    public void Invalidate(string host)
    {
        if (Normalize(host) is { } normalized)
        {
            cache.Remove(CacheKey(normalized));
        }
    }

    private async Task<ResolvedTenant?> LookupAsync(string host, CancellationToken ct)
    {
        // Tenants are platform-level rows, so no tenant filter applies here.
        var tenants = db.Tenants.AsNoTracking();

        var alias = _options.DevHostAliases.FirstOrDefault(a => string.Equals(a.Host, host, StringComparison.OrdinalIgnoreCase));
        if (alias is not null)
        {
            return await Project(tenants.Where(t => t.Slug == alias.Slug), ct);
        }

        var hostWithoutPort = host.Split(':')[0];
        var rootSuffix = "." + _options.RootDomain.ToLowerInvariant();
        if (hostWithoutPort.EndsWith(rootSuffix, StringComparison.Ordinal))
        {
            var slug = hostWithoutPort[..^rootSuffix.Length];
            if (slug.Length > 0 && !slug.Contains('.'))
            {
                return await Project(tenants.Where(t => t.Slug == slug), ct);
            }

            return null;
        }

        return await Project(tenants.Where(t => t.CustomDomain == hostWithoutPort), ct);
    }

    private static Task<ResolvedTenant?> Project(IQueryable<Tenant> query, CancellationToken ct) =>
        query.Select(t => new ResolvedTenant(t.Id, t.Slug, t.Status)).SingleOrDefaultAsync(ct);

    public static string? Normalize(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Length > 300)
        {
            return null;
        }

        var value = host.Trim().TrimEnd('.').ToLowerInvariant();
        return value.StartsWith("www.", StringComparison.Ordinal) ? value[4..] : value;
    }

    private static string CacheKey(string host) => "tenant-host:" + host;
}
