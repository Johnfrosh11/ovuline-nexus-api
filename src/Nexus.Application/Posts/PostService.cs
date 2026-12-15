using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;
using Nexus.Application.Social;
using Nexus.Domain.Media;
using Nexus.Domain.Posts;
using Nexus.Domain.Social;

namespace Nexus.Application.Posts;

/// <summary>Compose once, publish everywhere: checks, creation, sending and status.</summary>
public sealed partial class PostService(
    INexusDbContext db,
    ICurrentTenant currentTenant,
    ICurrentUser currentUser,
    IMediaStorage storage,
    IBackgroundJobs jobs,
    ISocialPublisherFactory publishers,
    IOptions<MediaOptions> mediaOptions,
    TimeProvider clock,
    ILogger<PostService> logger)
{
    public const int MaxTextLength = 5000;
    public const int MaxImages = 10;

    /// <summary>Formats every network in Phase 1 accepts for direct uploads.</summary>
    public static readonly IReadOnlyDictionary<string, (PostMediaType Type, string Extension)> UploadTypes =
        new Dictionary<string, (PostMediaType, string)>(StringComparer.OrdinalIgnoreCase)
        {
            ["image/jpeg"] = (PostMediaType.Image, "jpg"),
            ["image/png"] = (PostMediaType.Image, "png"),
            ["video/mp4"] = (PostMediaType.Video, "mp4"),
            ["video/quicktime"] = (PostMediaType.Video, "mov"),
        };

    private static readonly TimeSpan MaxScheduleAhead = TimeSpan.FromDays(90);
    private static readonly TimeSpan UnsentGiveUpAfter = TimeSpan.FromHours(24);
    private static readonly TimeSpan StatusCheckDelay = TimeSpan.FromSeconds(30);

    [GeneratedRegex("^tenants/(?<tenant>[0-9a-f-]{36})/posts/[0-9a-f-]{36}\\.(jpg|png|mp4|mov)$")]
    private static partial Regex UploadKeyPattern();

    private readonly MediaOptions _media = mediaOptions.Value;

    public CreatePostMediaUploadResponse CreateMediaUpload(CreatePostMediaUploadRequest request)
    {
        var tenantId = currentTenant.RequireTenantId();
        var known = UploadTypes.TryGetValue(request.ContentType ?? string.Empty, out var type);
        var limit = known && type.Type == PostMediaType.Video ? _media.MaxVideoBytes : _media.MaxImageBytes;
        new Validator()
            .NotBlank(request.FileName, "fileName", 200)
            .Require(known, "contentType", "Upload a JPEG or PNG image, or an MP4 or MOV video.")
            .Require(request.SizeBytes > 0 && request.SizeBytes <= limit, "sizeBytes", $"This file is too large (limit {limit / (1024 * 1024)} MB).")
            .ThrowIfInvalid();

        var key = $"tenants/{tenantId}/posts/{Guid.CreateVersion7()}.{type.Extension}";
        var contentType = request.ContentType!.ToLowerInvariant();
        var url = storage.CreateUploadUrl(key, contentType, _media.UploadUrlLifetime);
        return new CreatePostMediaUploadResponse(key, url.ToString(), contentType, clock.GetUtcNow() + _media.UploadUrlLifetime);
    }

    public async Task<CheckPostResponse> CheckAsync(CheckPostRequest request, CancellationToken ct)
    {
        var media = await ResolveMediaAsync(request.Media, verifyUploads: false, ct);
        var checks = await CheckPlatformsAsync(request.Platforms, media.Select(m => m.MediaType).ToList(), ct);
        return new CheckPostResponse(checks.Select(c => c.Check).ToList());
    }

    public async Task<PostDto> CreateAsync(CreatePostRequest request, CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var userId = currentUser.RequireUserId();
        var now = clock.GetUtcNow();

        var v = new Validator()
            .MaxLength(request.Text, "text", MaxTextLength)
            .Require(request.Platforms is { Count: > 0 }, "platforms", "Pick at least one network.")
            .Require(!string.IsNullOrWhiteSpace(request.Text) || request.Media is { Count: > 0 }, "text", "Write something or add a photo or video.")
            .Require(request.ScheduledAt is null || request.ScheduledAt > now.AddMinutes(1), "scheduledAt", "Pick a time in the future.")
            .Require(request.ScheduledAt is null || request.ScheduledAt < now + MaxScheduleAhead, "scheduledAt", "Schedule at most 90 days ahead.");
        v.ThrowIfInvalid();

        var media = await ResolveMediaAsync(request.Media ?? [], verifyUploads: true, ct);
        var checks = await CheckPlatformsAsync(request.Platforms!, media.Select(m => m.MediaType).ToList(), ct);
        if (!checks.Any(c => c.Check.WillSend))
        {
            var reasons = checks.Select(c => $"{c.Check.DisplayName}: {c.Check.Reason}").ToArray();
            throw new ValidationException(new Dictionary<string, string[]> { ["platforms"] = reasons });
        }

        var post = new Post
        {
            Text = request.Text?.Trim() ?? string.Empty,
            ScheduledAt = request.ScheduledAt,
            Status = request.ScheduledAt is null ? PostStatus.Sending : PostStatus.Scheduled,
            CreatedBy = userId,
            CreatedAt = now,
        };
        for (var i = 0; i < media.Count; i++)
        {
            media[i].PostId = post.Id;
            media[i].SortOrder = i;
            post.Media.Add(media[i]);
        }

        foreach (var (platform, check) in checks)
        {
            post.Targets.Add(new PostTarget
            {
                PostId = post.Id,
                Platform = platform,
                Status = check.WillSend ? PostTargetStatus.Pending : PostTargetStatus.Skipped,
                Error = check.WillSend ? null : check.Reason,
            });
        }

        db.Posts.Add(post);
        await db.SaveChangesAsync(ct);

        post.JobId = jobs.EnqueuePublishPost(tenantId, post.Id, request.ScheduledAt);
        await db.SaveChangesAsync(ct);
        return ToDto(post);
    }

    public async Task<PostPage> ListAsync(int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 50);
        var query = db.Posts.AsNoTracking();
        var total = await query.CountAsync(ct);
        var posts = await query
            .Include(p => p.Media)
            .Include(p => p.Targets)
            .OrderByDescending(p => p.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .AsSplitQuery()
            .ToListAsync(ct);
        return new PostPage(posts.Select(ToDto).ToList(), page, pageSize, total);
    }

    public async Task<PostDto> GetAsync(Guid id, CancellationToken ct) => ToDto(await LoadAsync(id, ct));

    /// <summary>Deletes a post that has not been sent yet and cancels its job.</summary>
    public async Task CancelAsync(Guid id, CancellationToken ct)
    {
        var post = await LoadAsync(id, ct);
        if (post.Status is not (PostStatus.Scheduled or PostStatus.Draft))
        {
            throw new ConflictException("Only scheduled posts that have not been sent can be cancelled.");
        }

        if (post.JobId is not null)
        {
            jobs.Cancel(post.JobId);
        }

        db.Posts.Remove(post);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Background job: sends the post to the provider. Throws on retryable failures so the job retries.</summary>
    public async Task PublishAsync(Guid postId, CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var post = await db.Posts.Include(p => p.Media).Include(p => p.Targets).AsSplitQuery()
            .SingleOrDefaultAsync(p => p.Id == postId, ct);
        if (post is null || post.Status is not (PostStatus.Scheduled or PostStatus.Sending) || post.ExternalPostId is not null)
        {
            return;
        }

        var now = clock.GetUtcNow();
        post.Status = PostStatus.Sending;
        var channels = await db.SocialChannels.ToDictionaryAsync(c => c.Platform, ct);

        var targets = new List<PostRequestTarget>();
        foreach (var target in post.Targets.Where(t => t.Status == PostTargetStatus.Pending))
        {
            target.AttemptedAt = now;
            if (channels.TryGetValue(target.Platform, out var channel) && channel is { IsEnabled: true, IsLinked: true, ExternalAccountId: not null })
            {
                targets.Add(new PostRequestTarget(target.Platform, channel.ExternalAccountId));
            }
            else
            {
                target.Status = PostTargetStatus.Failed;
                target.Error = $"{PlatformRules.For(target.Platform).DisplayName} was switched off or disconnected before the post was sent.";
            }
        }

        if (targets.Count == 0)
        {
            post.Status = RollUp(post.Targets);
            await db.SaveChangesAsync(ct);
            return;
        }

        var media = post.Media.OrderBy(m => m.SortOrder)
            .Select(m => new PostRequestMedia(storage.CreateDownloadUrl(m.BlobUrl, _media.ProviderDownloadLifetime), m.MediaType, m.ContentType, m.SizeBytes))
            .ToList();

        var tenant = await db.Tenants.SingleAsync(t => t.Id == tenantId, ct);
        try
        {
            var result = await publishers.For(tenant).PublishAsync(tenant, new PostRequest(post.Id.ToString(), post.Text, targets, media), ct);
            post.ExternalPostId = result.ExternalPostId;
            post.SentAt = now;

            // Webhooks normally report the outcome; this check catches any that never arrive.
            jobs.EnqueueSyncPostStatus(tenantId, post.Id, StatusCheckDelay);
        }
        catch (ProviderException ex) when (!ex.Retryable)
        {
            logger.LogWarning(ex, "Provider refused post {PostId}", post.Id);
            foreach (var target in post.Targets.Where(t => t.Status == PostTargetStatus.Pending))
            {
                target.Status = PostTargetStatus.Failed;
                target.Error = ex.Message;
            }

            post.Status = RollUp(post.Targets);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>Reads the post's outcome from the provider and updates every target.</summary>
    public async Task SyncStatusAsync(Guid postId, CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var post = await db.Posts.Include(p => p.Targets).SingleOrDefaultAsync(p => p.Id == postId, ct);
        if (post is null || post.Status != PostStatus.Sending)
        {
            return;
        }

        if (post.ExternalPostId is null)
        {
            // Never reached the provider (the send job ran out of retries). Try again for a day, then give up.
            var due = post.ScheduledAt ?? post.CreatedAt;
            if (clock.GetUtcNow() - due < UnsentGiveUpAfter)
            {
                await PublishAsync(postId, ct);
                return;
            }

            foreach (var target in post.Targets.Where(t => t.Status == PostTargetStatus.Pending))
            {
                target.Status = PostTargetStatus.Failed;
                target.Error = "The post could not be sent. Please try posting it again.";
            }

            post.Status = RollUp(post.Targets);
            await db.SaveChangesAsync(ct);
            return;
        }

        var tenant = await db.Tenants.SingleAsync(t => t.Id == tenantId, ct);
        var state = await publishers.For(tenant).GetPostAsync(tenant, post.ExternalPostId, ct);
        ApplyProviderState(post, state);
        await db.SaveChangesAsync(ct);
    }

    internal static void ApplyProviderState(Post post, ProviderPostState state)
    {
        foreach (var target in post.Targets.Where(t => t.Status != PostTargetStatus.Skipped))
        {
            var leg = state.Targets.FirstOrDefault(l => l.Platform == target.Platform);
            if (leg is null)
            {
                continue;
            }

            target.Status = leg.Status;
            target.ExternalPostId = leg.PlatformPostId ?? target.ExternalPostId;
            target.PostUrl = leg.PostUrl ?? target.PostUrl;
            target.Error = leg.Status == PostTargetStatus.Failed ? leg.Error ?? "The network refused the post." : null;
        }

        post.Status = RollUp(post.Targets);
    }

    internal static PostStatus RollUp(IEnumerable<PostTarget> targets)
    {
        var sent = targets.Where(t => t.Status != PostTargetStatus.Skipped).ToList();
        if (sent.Count == 0 || sent.Any(t => t.Status == PostTargetStatus.Pending))
        {
            return PostStatus.Sending;
        }

        var posted = sent.Count(t => t.Status is PostTargetStatus.Posted or PostTargetStatus.Deleted);
        if (posted == sent.Count)
        {
            return PostStatus.Done;
        }

        return posted > 0 ? PostStatus.PartlyFailed : PostStatus.Failed;
    }

    private async Task<List<(SocialPlatform Platform, PlatformCheck Check)>> CheckPlatformsAsync(
        IReadOnlyList<string> requested, IReadOnlyCollection<PostMediaType> media, CancellationToken ct)
    {
        currentTenant.RequireTenantId();
        var platforms = new List<SocialPlatform>();
        foreach (var slug in requested.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!SocialPlatformNames.TryParseSlug(slug, out var platform))
            {
                throw new ValidationException("platforms", $"Unknown network \"{slug}\".");
            }

            platforms.Add(platform);
        }

        var channels = await db.SocialChannels.AsNoTracking().ToDictionaryAsync(c => c.Platform, ct);
        return platforms.Select(platform =>
        {
            var rule = PlatformRules.For(platform);
            channels.TryGetValue(platform, out var channel);
            var reason = channel switch
            {
                null or { IsEnabled: false } => $"{rule.DisplayName} is switched off.",
                { IsLinked: false } => $"{rule.DisplayName} is not connected yet.",
                _ => PlatformRules.WhyNot(platform, media),
            };
            return (platform, new PlatformCheck(platform.ToSlug(), rule.DisplayName, reason is null, reason));
        }).ToList();
    }

    private async Task<List<PostMedia>> ResolveMediaAsync(IReadOnlyList<PostMediaInput> inputs, bool verifyUploads, CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var result = new List<PostMedia>();
        foreach (var (input, index) in inputs.Select((m, i) => (m, i)))
        {
            var field = $"media[{index}]";
            if (input.MediaAssetId is { } assetId)
            {
                var asset = await db.MediaAssets.AsNoTracking().SingleOrDefaultAsync(a => a.Id == assetId, ct)
                    ?? throw new ValidationException(field, "Pick an image from your media library.");
                if (asset.Status != MediaAssetStatus.Ready)
                {
                    throw new ValidationException(field, "This image is still being processed. Try again in a moment.");
                }

                result.Add(new PostMedia
                {
                    BlobUrl = asset.BlobPath,
                    ContentType = asset.ContentType,
                    MediaType = PostMediaType.Image,
                    SizeBytes = asset.SizeBytes,
                    MediaAssetId = asset.Id,
                    Uploaded = true,
                });
                continue;
            }

            var match = input.UploadKey is null ? null : UploadKeyPattern().Match(input.UploadKey);
            if (match is not { Success: true } || match.Groups["tenant"].Value != tenantId.ToString()
                || !UploadTypes.TryGetValue(input.ContentType ?? string.Empty, out var type))
            {
                throw new ValidationException(field, "This upload is not valid. Upload the file again.");
            }

            long size = 0;
            if (verifyUploads)
            {
                var info = await storage.GetInfoAsync(input.UploadKey!, ct)
                    ?? throw new ValidationException(field, "The upload did not finish. Upload the file again.");
                var limit = type.Type == PostMediaType.Video ? _media.MaxVideoBytes : _media.MaxImageBytes;
                if (info.SizeBytes > limit)
                {
                    throw new ValidationException(field, "This file is too large.");
                }

                size = info.SizeBytes;
            }

            result.Add(new PostMedia
            {
                BlobUrl = input.UploadKey!,
                ContentType = input.ContentType!.ToLowerInvariant(),
                MediaType = type.Type,
                SizeBytes = size,
                Uploaded = true,
            });
        }

        var videos = result.Count(m => m.MediaType == PostMediaType.Video);
        new Validator()
            .Require(videos <= 1, "media", "Add one video per post.")
            .Require(videos == 0 || result.Count == 1, "media", "A post can have one video or up to 10 photos, not both.")
            .Require(result.Count <= MaxImages, "media", $"Add at most {MaxImages} photos.")
            .ThrowIfInvalid();
        return result;
    }

    private async Task<Post> LoadAsync(Guid id, CancellationToken ct) =>
        await db.Posts.Include(p => p.Media).Include(p => p.Targets).AsSplitQuery().SingleOrDefaultAsync(p => p.Id == id, ct)
        ?? throw new NotFoundException("Post");

    private PostDto ToDto(Post post) => new(
        post.Id,
        post.Text,
        post.Status,
        post.ScheduledAt,
        post.CreatedAt,
        post.SentAt,
        post.Media.OrderBy(m => m.SortOrder)
            .Select(m => new PostMediaDto(m.MediaType, m.ContentType, m.SizeBytes, m.MediaType == PostMediaType.Image ? storage.CreateDownloadUrl(m.BlobUrl, TimeSpan.FromHours(1)).ToString() : null))
            .ToList(),
        post.Targets.OrderBy(t => t.Platform)
            .Select(t => new PostTargetDto(t.Platform.ToSlug(), t.Status, t.PostUrl, t.Error, t.AttemptedAt))
            .ToList());
}
