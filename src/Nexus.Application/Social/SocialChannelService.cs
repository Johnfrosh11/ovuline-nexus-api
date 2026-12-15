using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Nexus.Application.Abstractions;
using Nexus.Application.Common;
using Nexus.Domain.Social;

namespace Nexus.Application.Social;

public sealed record ChannelDto(
    string Platform,
    string DisplayName,
    bool IsEnabled,
    bool IsLinked,
    string? AccountName,
    DateTimeOffset? LinkedAt,
    bool TextOnlyAllowed,
    string Needs,
    string ClientMustHave);

public sealed record SetChannelRequest(bool IsEnabled);

public sealed record ConnectRequest(string ReturnUrl);

public sealed record ConnectResponse(string Url);

public sealed class SocialChannelService(
    INexusDbContext db,
    ICurrentTenant currentTenant,
    ISocialPublisherFactory publishers,
    TimeProvider clock,
    ILogger<SocialChannelService> logger)
{
    public async Task<IReadOnlyList<ChannelDto>> ListAsync(CancellationToken ct)
    {
        var channels = await EnsureChannelsAsync(ct);
        return channels.OrderBy(c => c.Platform).Select(ToDto).ToList();
    }

    public async Task<ChannelDto> SetEnabledAsync(SocialPlatform platform, SetChannelRequest request, CancellationToken ct)
    {
        var channels = await EnsureChannelsAsync(ct);
        var channel = channels.Single(c => c.Platform == platform);
        channel.IsEnabled = request.IsEnabled;
        await db.SaveChangesAsync(ct);
        return ToDto(channel);
    }

    public async Task<ConnectResponse> ConnectAsync(SocialPlatform platform, ConnectRequest request, string allowedOrigin, CancellationToken ct)
    {
        // The return URL must point back at this tenant's own site, so the link cannot be used to redirect elsewhere.
        if (!Uri.TryCreate(request.ReturnUrl, UriKind.Absolute, out var returnUri)
            || !string.Equals(returnUri.GetLeftPart(UriPartial.Authority), allowedOrigin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
        {
            throw new ValidationException("returnUrl", "The return link must be on this site.");
        }

        var tenantId = currentTenant.RequireTenantId();
        var tenant = await db.Tenants.SingleAsync(t => t.Id == tenantId, ct);
        var publisher = publishers.For(tenant);

        if (string.IsNullOrEmpty(tenant.ProviderProfileKey))
        {
            tenant.ProviderProfileKey = await publisher.EnsureProfileAsync(tenant, ct);
            await db.SaveChangesAsync(ct);
        }

        var url = await publisher.GetConnectLinkAsync(tenant, platform, returnUri.ToString(), ct);
        return new ConnectResponse(url);
    }

    /// <summary>Reads the linked accounts from the provider and updates every channel.</summary>
    public async Task<IReadOnlyList<ChannelDto>> SyncAsync(CancellationToken ct)
    {
        var tenantId = currentTenant.RequireTenantId();
        var tenant = await db.Tenants.SingleAsync(t => t.Id == tenantId, ct);
        var channels = await EnsureChannelsAsync(ct);
        if (string.IsNullOrEmpty(tenant.ProviderProfileKey))
        {
            return channels.OrderBy(c => c.Platform).Select(ToDto).ToList();
        }

        var accounts = await publishers.For(tenant).GetLinkedAccountsAsync(tenant, ct);
        var now = clock.GetUtcNow();
        foreach (var channel in channels)
        {
            // Prefer an account that can post; a tenant normally has one per network.
            var account = accounts.Where(a => a.Platform == channel.Platform).OrderByDescending(a => a.CanPost).FirstOrDefault();
            if (account is null)
            {
                if (channel.IsLinked)
                {
                    logger.LogInformation("Tenant {TenantId} lost its {Platform} connection", tenantId, channel.Platform);
                }

                channel.IsLinked = false;
                channel.ExternalAccountId = null;
                channel.AccountName = null;
                channel.LinkedAt = null;
                continue;
            }

            var newlyLinked = !channel.IsLinked || channel.ExternalAccountId != account.ExternalAccountId;
            channel.IsLinked = account.CanPost;
            channel.ExternalAccountId = account.ExternalAccountId;
            channel.AccountName = account.Name;
            if (newlyLinked && account.CanPost)
            {
                channel.LinkedAt = now;
            }
        }

        await db.SaveChangesAsync(ct);
        return channels.OrderBy(c => c.Platform).Select(ToDto).ToList();
    }

    private async Task<List<SocialChannel>> EnsureChannelsAsync(CancellationToken ct)
    {
        currentTenant.RequireTenantId();
        var channels = await db.SocialChannels.ToListAsync(ct);
        var missing = SocialPlatformNames.All.Where(p => channels.All(c => c.Platform != p)).ToList();
        if (missing.Count > 0)
        {
            foreach (var platform in missing)
            {
                // Scope doc: all networks start off until the client switches them on.
                var channel = new SocialChannel { Platform = platform, IsEnabled = false };
                db.SocialChannels.Add(channel);
                channels.Add(channel);
            }

            await db.SaveChangesAsync(ct);
        }

        return channels;
    }

    private static ChannelDto ToDto(SocialChannel c)
    {
        var rule = PlatformRules.For(c.Platform);
        var needs = rule.Needs switch
        {
            MediaRequirement.ImageOrVideo => "image or video",
            MediaRequirement.Video => "video",
            _ => "nothing extra",
        };
        return new ChannelDto(c.Platform.ToSlug(), rule.DisplayName, c.IsEnabled, c.IsLinked, c.AccountName, c.LinkedAt, rule.TextOnlyAllowed, needs, rule.ClientMustHave);
    }
}
