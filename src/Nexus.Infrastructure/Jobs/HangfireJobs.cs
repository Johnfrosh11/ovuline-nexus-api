using Hangfire;
using Nexus.Application.Abstractions;
using Nexus.Application.Media;
using Nexus.Application.Posts;
using Nexus.Application.Social;

namespace Nexus.Infrastructure.Jobs;

/// <summary>
/// Hangfire entry points. Each job runs in its own DI scope and sets the tenant first,
/// so every query inside it is filtered to that tenant.
/// </summary>
public sealed class TenantJobs(
    ITenantContextSetter tenant,
    PostService posts,
    MediaService media,
    SocialChannelService channels)
{
    [AutomaticRetry(Attempts = 5, DelaysInSeconds = [30, 60, 120, 300, 600])]
    [Queue("posts")]
    public Task PublishPostAsync(Guid tenantId, Guid postId, CancellationToken ct)
    {
        tenant.SetTenant(tenantId);
        return posts.PublishAsync(postId, ct);
    }

    [AutomaticRetry(Attempts = 3)]
    [Queue("posts")]
    public Task SyncPostStatusAsync(Guid tenantId, Guid postId, CancellationToken ct)
    {
        tenant.SetTenant(tenantId);
        return posts.SyncStatusAsync(postId, ct);
    }

    [AutomaticRetry(Attempts = 3)]
    public Task ProcessImageAsync(Guid tenantId, Guid assetId, CancellationToken ct)
    {
        tenant.SetTenant(tenantId);
        return media.ProcessVariantsAsync(assetId, ct);
    }

    [AutomaticRetry(Attempts = 3)]
    public Task SyncChannelsAsync(Guid tenantId, CancellationToken ct)
    {
        tenant.SetTenant(tenantId);
        return channels.SyncAsync(ct);
    }
}

public sealed class PlatformJobs(SocialEventsService events)
{
    public const string ReconcilePostsId = "reconcile-posts";

    [AutomaticRetry(Attempts = 0)]
    [DisableConcurrentExecution(timeoutInSeconds: 60)]
    public Task ReconcilePostsAsync(CancellationToken ct) => events.ReconcileAsync(ct);
}

public sealed class HangfireBackgroundJobs(IBackgroundJobClient client) : IBackgroundJobs
{
    public string EnqueuePublishPost(Guid tenantId, Guid postId, DateTimeOffset? runAt) =>
        runAt is { } at
            ? client.Schedule<TenantJobs>(j => j.PublishPostAsync(tenantId, postId, CancellationToken.None), at)
            : client.Enqueue<TenantJobs>(j => j.PublishPostAsync(tenantId, postId, CancellationToken.None));

    public void Cancel(string jobId) => client.Delete(jobId);

    public void EnqueueImageVariants(Guid tenantId, Guid mediaAssetId) =>
        client.Enqueue<TenantJobs>(j => j.ProcessImageAsync(tenantId, mediaAssetId, CancellationToken.None));

    public void EnqueueSyncPostStatus(Guid tenantId, Guid postId, TimeSpan? delay = null)
    {
        if (delay is { } wait)
        {
            client.Schedule<TenantJobs>(j => j.SyncPostStatusAsync(tenantId, postId, CancellationToken.None), wait);
        }
        else
        {
            client.Enqueue<TenantJobs>(j => j.SyncPostStatusAsync(tenantId, postId, CancellationToken.None));
        }
    }

    public void EnqueueSyncChannels(Guid tenantId) =>
        client.Enqueue<TenantJobs>(j => j.SyncChannelsAsync(tenantId, CancellationToken.None));
}
