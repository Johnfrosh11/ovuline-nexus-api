using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nexus.Application.Abstractions;
using Nexus.Domain.Auditing;
using Nexus.Domain.Posts;
using Nexus.Domain.Tenants;

namespace Nexus.Application.Social;

/// <summary>
/// Turns provider webhooks into hub work. Runs without a tenant: it only reads
/// platform-level lookups and hands each change to a job that opens the tenant's scope.
/// </summary>
public sealed class SocialEventsService(
    INexusDbContext db,
    IBackgroundJobs jobs,
    TimeProvider clock,
    ILogger<SocialEventsService> logger)
{
    private static readonly TimeSpan ReconcileAfter = TimeSpan.FromMinutes(5);

    /// <returns>False when this event id was already handled (providers deliver at least once).</returns>
    public async Task<bool> TryRecordEventAsync(SocialProvider provider, string eventId, CancellationToken ct)
    {
        var providerName = provider.ToString();
        if (await db.ProcessedWebhookEvents.AnyAsync(e => e.Provider == providerName && e.EventId == eventId, ct))
        {
            return false;
        }

        db.ProcessedWebhookEvents.Add(new ProcessedWebhookEvent { Provider = providerName, EventId = eventId, ReceivedAt = clock.GetUtcNow() });
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException)
        {
            // A concurrent delivery of the same event won the insert.
            return false;
        }
    }

    public async Task OnPostChangedAsync(string externalPostId, CancellationToken ct)
    {
        var post = await db.Posts.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.ExternalPostId == externalPostId)
            .Select(p => new { p.Id, p.TenantId })
            .SingleOrDefaultAsync(ct);
        if (post is null)
        {
            logger.LogInformation("Webhook for unknown provider post {ExternalPostId}", externalPostId);
            return;
        }

        jobs.EnqueueSyncPostStatus(post.TenantId, post.Id);
    }

    public async Task OnAccountsChangedAsync(Guid tenantId, CancellationToken ct)
    {
        if (await db.Tenants.AnyAsync(t => t.Id == tenantId, ct))
        {
            jobs.EnqueueSyncChannels(tenantId);
        }
    }

    /// <summary>Recurring job: catches posts whose webhook was lost or whose send never reached the provider.</summary>
    public async Task ReconcileAsync(CancellationToken ct)
    {
        var cutoff = clock.GetUtcNow() - ReconcileAfter;
        var stale = await db.Posts.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.Status == PostStatus.Sending && (p.SentAt ?? p.ScheduledAt ?? p.CreatedAt) < cutoff)
            .Select(p => new { p.Id, p.TenantId })
            .Take(200)
            .ToListAsync(ct);
        foreach (var post in stale)
        {
            jobs.EnqueueSyncPostStatus(post.TenantId, post.Id);
        }
    }
}
