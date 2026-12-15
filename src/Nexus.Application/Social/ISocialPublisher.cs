using Nexus.Domain.Posts;
using Nexus.Domain.Social;
using Nexus.Domain.Tenants;

namespace Nexus.Application.Social;

/// <summary>
/// The only way the hub reaches a posting provider. One adapter per provider
/// (<c>ZernioPublisher</c> now, <c>OutstandPublisher</c> later); the tenant's
/// <see cref="Tenant.Provider"/> picks which one through <see cref="ISocialPublisherFactory"/>.
/// </summary>
/// <remarks>
/// Extends the scope doc's three-method sketch with what the flows need:
/// a profile per tenant, the linked accounts and the outcome of a post.
/// </remarks>
public interface ISocialPublisher
{
    SocialProvider Provider { get; }

    /// <summary>Creates the tenant's profile at the provider if it has none; returns its key.</summary>
    Task<string> EnsureProfileAsync(Tenant tenant, CancellationToken cancellationToken);

    /// <summary>A link that takes the client to connect one network, then back to <paramref name="returnUrl"/>.</summary>
    Task<string> GetConnectLinkAsync(Tenant tenant, SocialPlatform platform, string returnUrl, CancellationToken cancellationToken);

    Task<IReadOnlyList<LinkedAccount>> GetLinkedAccountsAsync(Tenant tenant, CancellationToken cancellationToken);

    Task<PublishResult> PublishAsync(Tenant tenant, PostRequest post, CancellationToken cancellationToken);

    Task<ProviderPostState> GetPostAsync(Tenant tenant, string externalPostId, CancellationToken cancellationToken);

    Task<DeleteResult> DeleteAsync(Tenant tenant, string externalPostId, CancellationToken cancellationToken);
}

public interface ISocialPublisherFactory
{
    ISocialPublisher For(Tenant tenant);
}

public sealed record LinkedAccount(SocialPlatform Platform, string ExternalAccountId, string? Name, bool CanPost);

public sealed record PostRequest(
    string IdempotencyKey,
    string Text,
    IReadOnlyList<PostRequestTarget> Targets,
    IReadOnlyList<PostRequestMedia> Media);

public sealed record PostRequestTarget(SocialPlatform Platform, string ExternalAccountId);

public sealed record PostRequestMedia(Uri Url, PostMediaType Type, string ContentType, long SizeBytes);

public sealed record PublishResult(string ExternalPostId);

public sealed record DeleteResult(bool Deleted, string? Error);

/// <summary>Where a post stands at the provider, mapped to the hub's own statuses.</summary>
public sealed record ProviderPostState(string ExternalPostId, IReadOnlyList<ProviderTargetState> Targets);

public sealed record ProviderTargetState(
    SocialPlatform Platform,
    string ExternalAccountId,
    PostTargetStatus Status,
    string? PlatformPostId,
    string? PostUrl,
    string? Error);
