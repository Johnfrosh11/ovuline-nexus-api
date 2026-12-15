using Nexus.Domain.Posts;

namespace Nexus.Application.Posts;

public sealed record PostMediaInput(Guid? MediaAssetId, string? UploadKey, string? ContentType);

public sealed record CheckPostRequest(string Text, IReadOnlyList<string> Platforms, IReadOnlyList<PostMediaInput> Media);

public sealed record PlatformCheck(string Platform, string DisplayName, bool WillSend, string? Reason);

public sealed record CheckPostResponse(IReadOnlyList<PlatformCheck> Platforms);

public sealed record CreatePostRequest(string Text, IReadOnlyList<string> Platforms, IReadOnlyList<PostMediaInput> Media, DateTimeOffset? ScheduledAt);

public sealed record CreatePostMediaUploadRequest(string FileName, string ContentType, long SizeBytes);

public sealed record CreatePostMediaUploadResponse(string UploadKey, string UploadUrl, string ContentType, DateTimeOffset ExpiresAt);

public sealed record PostTargetDto(string Platform, PostTargetStatus Status, string? PostUrl, string? Error, DateTimeOffset? AttemptedAt);

public sealed record PostMediaDto(PostMediaType Type, string ContentType, long SizeBytes, string? PreviewUrl);

public sealed record PostDto(
    Guid Id,
    string Text,
    PostStatus Status,
    DateTimeOffset? ScheduledAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SentAt,
    IReadOnlyList<PostMediaDto> Media,
    IReadOnlyList<PostTargetDto> Targets);

public sealed record PostPage(IReadOnlyList<PostDto> Items, int Page, int PageSize, int Total);
