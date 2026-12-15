using System.Collections.Concurrent;
using Nexus.Application.Social;
using Nexus.Domain.Posts;
using Nexus.Domain.Social;
using Nexus.Domain.Tenants;

namespace Nexus.Infrastructure.Social.Fake;

/// <summary>
/// Development and test stand-in for a posting provider. "Connecting" links the account at once,
/// and every post is reported as posted. Text containing <c>#fail</c> fails, for testing error states.
/// </summary>
public sealed class FakeSocialPublisher : ISocialPublisher
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<SocialPlatform, LinkedAccount>> _accounts = new();
    private readonly ConcurrentDictionary<string, PostRequest> _posts = new();

    public SocialProvider Provider => SocialProvider.Zernio;

    public Task<string> EnsureProfileAsync(Tenant tenant, CancellationToken cancellationToken) =>
        Task.FromResult(tenant.ProviderProfileKey ?? $"fake-profile-{tenant.Id:N}");

    public Task<string> GetConnectLinkAsync(Tenant tenant, SocialPlatform platform, string returnUrl, CancellationToken cancellationToken)
    {
        var accounts = _accounts.GetOrAdd(tenant.ProviderProfileKey!, _ => new());
        accounts[platform] = new LinkedAccount(platform, $"fake-{platform.ToSlug()}-{tenant.Slug}", $"{tenant.Name} ({platform})", true);
        var separator = returnUrl.Contains('?') ? '&' : '?';
        return Task.FromResult($"{returnUrl}{separator}connected=1&platform={platform.ToSlug()}");
    }

    public Task<IReadOnlyList<LinkedAccount>> GetLinkedAccountsAsync(Tenant tenant, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<LinkedAccount>>(
            _accounts.TryGetValue(tenant.ProviderProfileKey ?? string.Empty, out var accounts) ? accounts.Values.ToList() : []);

    public Task<PublishResult> PublishAsync(Tenant tenant, PostRequest post, CancellationToken cancellationToken)
    {
        var id = $"fake-post-{post.IdempotencyKey}";
        _posts.TryAdd(id, post);
        return Task.FromResult(new PublishResult(id));
    }

    public Task<ProviderPostState> GetPostAsync(Tenant tenant, string externalPostId, CancellationToken cancellationToken)
    {
        if (!_posts.TryGetValue(externalPostId, out var post))
        {
            return Task.FromResult(new ProviderPostState(externalPostId, []));
        }

        var fail = post.Text.Contains("#fail", StringComparison.OrdinalIgnoreCase);
        var targets = post.Targets.Select((t, i) => fail && i == 0
            ? new ProviderTargetState(t.Platform, t.ExternalAccountId, PostTargetStatus.Failed, null, null, "Simulated failure (#fail).")
            : new ProviderTargetState(t.Platform, t.ExternalAccountId, PostTargetStatus.Posted, $"{t.Platform.ToSlug()}-123", $"https://example.com/{t.Platform.ToSlug()}/{externalPostId}", null)).ToList();
        return Task.FromResult(new ProviderPostState(externalPostId, targets));
    }

    public Task<DeleteResult> DeleteAsync(Tenant tenant, string externalPostId, CancellationToken cancellationToken) =>
        Task.FromResult(new DeleteResult(_posts.TryRemove(externalPostId, out _), null));
}
