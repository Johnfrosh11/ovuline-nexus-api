using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Nexus.Application.Common;
using Nexus.Application.Social;
using Nexus.Domain.Posts;
using Nexus.Domain.Social;
using Nexus.Domain.Tenants;

namespace Nexus.Infrastructure.Social.Zernio;

/// <summary>
/// <see cref="ISocialPublisher"/> on Zernio API v2. Zernio's .NET SDK only covers v1, so this is a
/// thin typed client over the routes in docs/integrations/zernio-v2.md.
/// </summary>
public sealed class ZernioPublisher(HttpClient http, ILogger<ZernioPublisher> logger) : ISocialPublisher
{
    /// <summary>Networks where the login ends in a pick (Facebook Pages, LinkedIn organizations, boards, locations).</summary>
    private static readonly HashSet<SocialPlatform> HostedSelection =
    [
        SocialPlatform.Facebook, SocialPlatform.Instagram, SocialPlatform.LinkedIn,
        SocialPlatform.Pinterest, SocialPlatform.GoogleBusiness, SocialPlatform.Snapchat,
    ];

    public SocialProvider Provider => SocialProvider.Zernio;

    public static string ToZernio(SocialPlatform platform) => platform switch
    {
        SocialPlatform.X => "twitter",
        _ => platform.ToSlug(),
    };

    public static bool TryFromZernio(string? value, out SocialPlatform platform)
    {
        if (string.Equals(value, "twitter", StringComparison.OrdinalIgnoreCase))
        {
            platform = SocialPlatform.X;
            return true;
        }

        return SocialPlatformNames.TryParseSlug(value, out platform);
    }

    public async Task<string> EnsureProfileAsync(Tenant tenant, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(tenant.ProviderProfileKey))
        {
            return tenant.ProviderProfileKey;
        }

        // externalId is our tenant id: Zernio keeps it unique, returns it on every webhook,
        // and a retried create answers 409 with the profile that already exists.
        var body = new JsonObject { ["name"] = $"{tenant.Name} ({tenant.Slug})", ["externalId"] = tenant.Id.ToString() };
        using var response = await SendAsync(HttpMethod.Post, "profiles", body, idempotencyKey: $"profile-{tenant.Id}", cancellationToken);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            var conflict = await ReadJsonAsync(response, cancellationToken);
            var existing = conflict?["error"]?["details"]?["existingProfileId"]?.GetValue<string>()
                ?? conflict?["details"]?["existingProfileId"]?.GetValue<string>();
            return existing ?? await FindProfileByExternalIdAsync(tenant.Id, cancellationToken)
                ?? throw new ProviderException("Zernio", "A profile with this name already exists.");
        }

        var created = await ReadSuccessAsync(response, cancellationToken);
        return created["id"]?.GetValue<string>() ?? throw new ProviderException("Zernio", "Profile created without an id.");
    }

    public async Task<string> GetConnectLinkAsync(Tenant tenant, SocialPlatform platform, string returnUrl, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["platform"] = ToZernio(platform),
            ["profileId"] = RequireProfile(tenant),
            ["redirectUrl"] = returnUrl,
        };
        if (HostedSelection.Contains(platform))
        {
            body["hostedSelection"] = true;
        }

        using var response = await SendAsync(HttpMethod.Post, "connections", body, Guid.NewGuid().ToString(), cancellationToken);
        var connection = await ReadSuccessAsync(response, cancellationToken);
        return connection["authUrl"]?.GetValue<string>()
            ?? throw new ProviderException("Zernio", $"No sign-in link came back for {platform} (status {connection["status"]}).");
    }

    public async Task<IReadOnlyList<LinkedAccount>> GetLinkedAccountsAsync(Tenant tenant, CancellationToken cancellationToken)
    {
        var profileId = RequireProfile(tenant);
        var accounts = new List<LinkedAccount>();
        string? cursor = null;
        do
        {
            var path = $"accounts?profileId={Uri.EscapeDataString(profileId)}&limit=100" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}");
            using var response = await SendAsync(HttpMethod.Get, path, null, null, cancellationToken);
            var page = await ReadSuccessAsync(response, cancellationToken);
            foreach (var item in page["data"]?.AsArray() ?? [])
            {
                if (item is null || !TryFromZernio(item["platform"]?.GetValue<string>(), out var platform))
                {
                    continue;
                }

                var status = item["status"]?.GetValue<string>();
                var name = item["displayName"]?.GetValue<string>() ?? item["username"]?.GetValue<string>();
                accounts.Add(new LinkedAccount(platform, item["id"]!.GetValue<string>(), name, status == "connected"));
            }

            cursor = page["pagination"]?["hasMore"]?.GetValue<bool>() == true ? page["pagination"]?["nextCursor"]?.GetValue<string>() : null;
        }
        while (cursor is not null);

        return accounts;
    }

    public async Task<PublishResult> PublishAsync(Tenant tenant, PostRequest post, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["content"] = post.Text,
            ["platforms"] = new JsonArray(post.Targets
                .Select(t => (JsonNode)new JsonObject { ["platform"] = ToZernio(t.Platform), ["accountId"] = t.ExternalAccountId })
                .ToArray()),
            ["publishNow"] = true,
            ["externalId"] = post.IdempotencyKey,
        };
        if (post.Media.Count > 0)
        {
            body["mediaItems"] = new JsonArray(post.Media
                .Select(m => (JsonNode)new JsonObject
                {
                    ["type"] = m.Type == PostMediaType.Video ? "video" : "image",
                    ["url"] = m.Url.ToString(),
                    ["mimeType"] = m.ContentType,
                })
                .ToArray());
        }

        // The same key on every retry of this post: Zernio replays the first answer instead of posting twice.
        using var response = await SendAsync(HttpMethod.Post, "posts", body, post.IdempotencyKey, cancellationToken);
        var created = await ReadSuccessAsync(response, cancellationToken);
        var id = created["id"]?.GetValue<string>() ?? created["post"]?["id"]?.GetValue<string>()
            ?? throw new ProviderException("Zernio", "The post was accepted without an id.");
        return new PublishResult(id);
    }

    public async Task<ProviderPostState> GetPostAsync(Tenant tenant, string externalPostId, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, $"posts/{Uri.EscapeDataString(externalPostId)}", null, null, cancellationToken);
        var post = await ReadSuccessAsync(response, cancellationToken);
        return ParsePost(externalPostId, post);
    }

    public async Task<DeleteResult> DeleteAsync(Tenant tenant, string externalPostId, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Delete, $"posts/{Uri.EscapeDataString(externalPostId)}", null, null, cancellationToken);
        if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound)
        {
            return new DeleteResult(true, null);
        }

        var error = await ReadJsonAsync(response, cancellationToken);
        if (error?["error"]?["code"]?.GetValue<string>() == "invalid_resource_state")
        {
            return new DeleteResult(false, "This post is already published. Delete it on each network.");
        }

        throw ToException(response.StatusCode, error);
    }

    internal static ProviderPostState ParsePost(string externalPostId, JsonNode post)
    {
        var targets = new List<ProviderTargetState>();
        foreach (var leg in post["platforms"]?.AsArray() ?? [])
        {
            if (leg is null || !TryFromZernio(leg["platform"]?.GetValue<string>(), out var platform))
            {
                continue;
            }

            var status = leg["status"]?.GetValue<string>() switch
            {
                "published" => PostTargetStatus.Posted,
                "failed" or "cancelled" => PostTargetStatus.Failed,
                _ => PostTargetStatus.Pending, // pending, processing, uploading
            };
            var errorNode = leg["error"];
            var error = errorNode switch
            {
                null => null,
                JsonValue v when v.TryGetValue<string>(out var s) => s,
                JsonObject o => o["message"]?.GetValue<string>(),
                _ => null,
            };
            if (leg["status"]?.GetValue<string>() == "cancelled")
            {
                error ??= "Cancelled at the posting provider.";
            }

            targets.Add(new ProviderTargetState(
                platform,
                leg["accountId"]?.GetValue<string>() ?? string.Empty,
                status,
                leg["platformPostId"]?.GetValue<string>(),
                leg["platformPostUrl"]?.GetValue<string>(),
                error));
        }

        return new ProviderPostState(externalPostId, targets);
    }

    private async Task<string?> FindProfileByExternalIdAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        string? cursor = null;
        do
        {
            using var response = await SendAsync(HttpMethod.Get, "profiles?limit=100" + (cursor is null ? string.Empty : $"&cursor={Uri.EscapeDataString(cursor)}"), null, null, cancellationToken);
            var page = await ReadSuccessAsync(response, cancellationToken);
            var match = page["data"]?.AsArray().FirstOrDefault(p => p?["externalId"]?.GetValue<string>() == tenantId.ToString());
            if (match is not null)
            {
                return match["id"]?.GetValue<string>();
            }

            cursor = page["pagination"]?["hasMore"]?.GetValue<bool>() == true ? page["pagination"]?["nextCursor"]?.GetValue<string>() : null;
        }
        while (cursor is not null);

        return null;
    }

    private static string RequireProfile(Tenant tenant) =>
        tenant.ProviderProfileKey ?? throw new InvalidOperationException("The tenant has no Zernio profile yet.");

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, JsonNode? body, string? idempotencyKey, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        try
        {
            return await http.SendAsync(request, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new ProviderException("Zernio", "Could not reach Zernio.", retryable: true, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new ProviderException("Zernio", "Zernio did not answer in time.", retryable: true, ex);
        }
    }

    private async Task<JsonNode> ReadSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var json = await ReadJsonAsync(response, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw ToException(response.StatusCode, json);
        }

        return json ?? new JsonObject();
    }

    private static async Task<JsonNode?> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private ProviderException ToException(HttpStatusCode status, JsonNode? body)
    {
        var error = body?["error"];
        var code = error?["code"]?.GetValue<string>();
        var message = error?["message"]?.GetValue<string>() ?? $"Request failed ({(int)status}).";
        var retryable = error?["retryable"]?.GetValue<bool>()
            ?? (status == HttpStatusCode.TooManyRequests || (int)status >= 500);
        logger.LogWarning("Zernio error {Status} {Code} {RequestId}: {Message}", (int)status, code, error?["requestId"]?.ToString(), message);

        if (status == HttpStatusCode.PaymentRequired)
        {
            return new ProviderException("Zernio", "The posting provider account needs attention (payment). The platform owner has been notified in the logs.");
        }

        return new ProviderException("Zernio", message, retryable);
    }
}
