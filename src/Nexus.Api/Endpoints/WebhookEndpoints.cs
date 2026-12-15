using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nexus.Application.Social;
using Nexus.Domain.Tenants;
using Nexus.Infrastructure.Persistence;
using Nexus.Infrastructure.Social.Zernio;

namespace Nexus.Api.Endpoints;

public static class WebhookEndpoints
{
    public static void MapWebhookEndpoints(this IEndpointRouteBuilder app)
    {
        // One route per provider (scope doc); each turns its provider's events into the hub's own updates.
        app.MapPost("/api/webhooks/zernio", HandleZernioAsync)
            .WithTags("Webhooks")
            .WithName("ZernioWebhook")
            .AllowAnonymous()
            .ExcludeFromDescription();
    }

    private static async Task<IResult> HandleZernioAsync(
        HttpRequest request,
        IOptions<ZernioOptions> options,
        SocialEventsService events,
        NexusDbContext db,
        TimeProvider clock,
        ILogger<ZernioOptions> logger,
        CancellationToken ct)
    {
        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        var h = request.Headers;
        var verified = ZernioWebhook.Verify(
            options.Value.WebhookSecret,
            body,
            h["webhook-id"].FirstOrDefault(),
            h["webhook-timestamp"].FirstOrDefault(),
            h["webhook-signature"].FirstOrDefault(),
            h["X-Zernio-Signature"].FirstOrDefault(),
            clock.GetUtcNow());
        if (!verified)
        {
            logger.LogWarning("Rejected a Zernio webhook with a bad or missing signature");
            return Results.BadRequest();
        }

        var evt = ZernioWebhook.Parse(body, h["webhook-id"].FirstOrDefault() ?? h["X-Zernio-Event-Id"].FirstOrDefault());
        if (evt is null)
        {
            return Results.Ok();
        }

        if (!await events.TryRecordEventAsync(SocialProvider.Zernio, evt.EventId, ct))
        {
            return Results.Ok();
        }

        if (evt.ExternalPostId is not null)
        {
            await events.OnPostChangedAsync(evt.ExternalPostId, ct);
        }
        else if (evt.Type.StartsWith("account.", StringComparison.Ordinal))
        {
            var tenantId = await FindTenantAsync(evt, db, ct);
            if (tenantId is { } id)
            {
                await events.OnAccountsChangedAsync(id, ct);
            }
        }

        return Results.Ok();
    }

    /// <summary>The profile's externalId is our tenant id; without it, match the (encrypted) profile id.</summary>
    private static async Task<Guid?> FindTenantAsync(ZernioWebhookEvent evt, NexusDbContext db, CancellationToken ct)
    {
        if (Guid.TryParse(evt.ExternalId, out var tenantId))
        {
            return tenantId;
        }

        if (evt.ProfileId is null)
        {
            return null;
        }

        // ProviderProfileKey is encrypted (not searchable), so compare after decrypting. Tenants are few.
        var tenants = await db.Tenants.AsNoTracking()
            .Where(t => t.Provider == SocialProvider.Zernio && t.ProviderProfileKey != null)
            .Select(t => new { t.Id, t.ProviderProfileKey })
            .ToListAsync(ct);
        return tenants.FirstOrDefault(t => t.ProviderProfileKey == evt.ProfileId)?.Id;
    }
}
