using Nexus.Domain.Common;
using Nexus.Domain.Social;

namespace Nexus.Domain.Posts;

public enum PostStatus
{
    Draft,
    Scheduled,
    Sending,
    Done,
    PartlyFailed,
    Failed,
}

public enum PostTargetStatus
{
    Pending,
    Posted,
    Failed,
    Deleted,
    Skipped,
}

public enum PostMediaType
{
    Image,
    Video,
}

public class Post : TenantEntity
{
    public string Text { get; set; } = string.Empty;
    public DateTimeOffset? ScheduledAt { get; set; }
    public PostStatus Status { get; set; } = PostStatus.Draft;
    public Guid CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }

    /// <summary>The provider's id for the whole post (Zernio has one post with a leg per platform).</summary>
    public string? ExternalPostId { get; set; }

    /// <summary>Hangfire job that sends this post, so a scheduled post can be cancelled.</summary>
    public string? JobId { get; set; }

    public List<PostMedia> Media { get; set; } = [];
    public List<PostTarget> Targets { get; set; } = [];
}

public class PostMedia : TenantEntity
{
    public Guid PostId { get; set; }

    /// <summary>Object key in R2 (<c>tenants/{tenantId}/posts/...</c>), not a public URL.</summary>
    public required string BlobUrl { get; set; }

    public PostMediaType MediaType { get; set; }
    public required string ContentType { get; set; }
    public long SizeBytes { get; set; }
    public int SortOrder { get; set; }

    /// <summary>Set when the media comes from the tenant's library rather than a direct upload.</summary>
    public Guid? MediaAssetId { get; set; }

    public bool Uploaded { get; set; }
}

public class PostTarget : TenantEntity
{
    public Guid PostId { get; set; }
    public SocialPlatform Platform { get; set; }
    public PostTargetStatus Status { get; set; } = PostTargetStatus.Pending;
    public string? ExternalPostId { get; set; }
    public string? PostUrl { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset? AttemptedAt { get; set; }
}
