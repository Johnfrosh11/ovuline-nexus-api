using Microsoft.EntityFrameworkCore;
using Nexus.Domain.Auditing;
using Nexus.Domain.Billing;
using Nexus.Domain.Identity;
using Nexus.Domain.Media;
using Nexus.Domain.Posts;
using Nexus.Domain.Site;
using Nexus.Domain.Social;
using Nexus.Domain.Tenants;

namespace Nexus.Application.Abstractions;

/// <summary>The tenant the current request or job acts for.</summary>
public interface ICurrentTenant
{
    /// <summary>The tenant id, or null when none is set (platform-level work only).</summary>
    Guid? TenantId { get; }

    /// <summary>The tenant id; throws when none is set, so tenant work fails closed.</summary>
    Guid RequireTenantId();
}

/// <summary>Sets the tenant for the current scope: the request pipeline and background jobs.</summary>
public interface ITenantContextSetter
{
    void SetTenant(Guid tenantId);
}

/// <summary>The signed-in hub user, when there is one.</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
    TenantRole? Role { get; }
    Guid RequireUserId();
}

public interface INexusDbContext
{
    DbSet<Tenant> Tenants { get; }
    DbSet<TenantUser> TenantUsers { get; }
    DbSet<PasswordResetToken> PasswordResetTokens { get; }
    DbSet<PlatformAdmin> PlatformAdmins { get; }
    DbSet<Theme> Themes { get; }
    DbSet<SiteContent> SiteContents { get; }
    DbSet<Service> Services { get; }
    DbSet<MediaAsset> MediaAssets { get; }
    DbSet<SocialChannel> SocialChannels { get; }
    DbSet<Post> Posts { get; }
    DbSet<PostMedia> PostMedia { get; }
    DbSet<PostTarget> PostTargets { get; }
    DbSet<Plan> Plans { get; }
    DbSet<Subscription> Subscriptions { get; }
    DbSet<Payment> Payments { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<ProcessedWebhookEvent> ProcessedWebhookEvents { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Object storage for tenant media (Cloudflare R2 in production).</summary>
public interface IMediaStorage
{
    /// <summary>A URL the browser can PUT the file to directly.</summary>
    Uri CreateUploadUrl(string key, string contentType, TimeSpan lifetime);

    /// <summary>A time-limited GET link, e.g. for the posting provider to fetch a video.</summary>
    Uri CreateDownloadUrl(string key, TimeSpan lifetime);

    /// <summary>The public CDN URL of an object in the public bucket.</summary>
    Uri GetPublicUrl(string key);

    Task<ObjectInfo?> GetInfoAsync(string key, CancellationToken cancellationToken);
    Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken);
    Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken);
    Task DeleteAsync(string key, CancellationToken cancellationToken);
}

public sealed record ObjectInfo(long SizeBytes, string? ContentType);

public sealed record EmailMessage(string To, string Subject, string Html, string Text, string? ReplyTo = null);

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}

/// <summary>Background work, behind an interface so tests can run it inline.</summary>
public interface IBackgroundJobs
{
    /// <returns>The job id.</returns>
    string EnqueuePublishPost(Guid tenantId, Guid postId, DateTimeOffset? runAt);

    void Cancel(string jobId);

    void EnqueueImageVariants(Guid tenantId, Guid mediaAssetId);

    /// <summary>Reads a post's outcome from the provider, now or after <paramref name="delay"/>.</summary>
    void EnqueueSyncPostStatus(Guid tenantId, Guid postId, TimeSpan? delay = null);

    void EnqueueSyncChannels(Guid tenantId);
}
