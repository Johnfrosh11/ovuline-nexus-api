using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nexus.Infrastructure.Social.Zernio;

public sealed record ZernioWebhookEvent(string EventId, string Type, string? ExternalPostId, string? ProfileId, string? ExternalId);

/// <summary>Verifies and reads Zernio webhooks, v2 (Standard Webhooks) and v1 envelopes.</summary>
public static class ZernioWebhook
{
    private static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    /// <summary>
    /// v2: <c>webhook-signature</c> holds <c>v1,</c> + base64 HMAC-SHA256 of <c>{webhook-id}.{webhook-timestamp}.{body}</c>.
    /// v1: <c>X-Zernio-Signature</c> holds the hex HMAC-SHA256 of the body.
    /// </summary>
    public static bool Verify(
        string secret,
        string rawBody,
        string? webhookId,
        string? webhookTimestamp,
        string? webhookSignature,
        string? legacySignature,
        DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(secret))
        {
            return false;
        }

        var key = KeyFrom(secret);
        if (!string.IsNullOrEmpty(webhookSignature))
        {
            if (string.IsNullOrEmpty(webhookId) || !long.TryParse(webhookTimestamp, out var seconds))
            {
                return false;
            }

            var sentAt = DateTimeOffset.FromUnixTimeSeconds(seconds);
            if ((now - sentAt).Duration() > Tolerance)
            {
                return false;
            }

            var expected = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{webhookId}.{webhookTimestamp}.{rawBody}"));
            foreach (var part in webhookSignature.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                var value = part.StartsWith("v1,", StringComparison.Ordinal) ? part[3..] : null;
                if (value is null)
                {
                    continue;
                }

                try
                {
                    if (CryptographicOperations.FixedTimeEquals(Convert.FromBase64String(value), expected))
                    {
                        return true;
                    }
                }
                catch (FormatException)
                {
                    // Not base64: try the next signature.
                }
            }

            return false;
        }

        if (!string.IsNullOrEmpty(legacySignature))
        {
            var expected = Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(rawBody))).ToLowerInvariant();
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(legacySignature.ToLowerInvariant()));
        }

        return false;
    }

    public static ZernioWebhookEvent? Parse(string rawBody, string? headerEventId)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(rawBody);
        }
        catch (JsonException)
        {
            return null;
        }

        if (root is null)
        {
            return null;
        }

        var type = Str(root["type"]) ?? Str(root["event"]);
        var id = headerEventId ?? Str(root["id"]);
        if (type is null || id is null)
        {
            return null;
        }

        // v2 puts the resource in data.object; v1 at the top level under its name.
        var obj = root["data"]?["object"];
        string? postId = null;
        string? profileId = null;
        if (type.StartsWith("post.", StringComparison.Ordinal))
        {
            postId = obj is not null ? Str(obj["id"]) ?? Str(obj["postId"]) : Str(root["post"]?["id"]) ?? Str(root["post"]?["_id"]);
        }

        if (type.StartsWith("account.", StringComparison.Ordinal))
        {
            profileId = obj is not null ? Str(obj["profileId"]) : Str(root["account"]?["profileId"]);
        }

        var externalId = Str(root["profiles"]?.AsArray().FirstOrDefault()?["externalId"]);
        profileId ??= Str(root["profiles"]?.AsArray().FirstOrDefault()?["id"]);
        return new ZernioWebhookEvent(id, type, postId, profileId, externalId);
    }

    private static byte[] KeyFrom(string secret)
    {
        if (secret.StartsWith("whsec_", StringComparison.Ordinal))
        {
            try
            {
                return Convert.FromBase64String(secret["whsec_".Length..]);
            }
            catch (FormatException)
            {
                // Zernio treats a whsec_ secret that is not valid base64 as text.
            }
        }

        return Encoding.UTF8.GetBytes(secret);
    }

    private static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
