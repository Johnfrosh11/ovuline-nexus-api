# Zernio API v2 — what the adapter uses

Read from https://docs.zernio.com on 2026-12-15. Zernio recommends v2 for new integrations;
v1 gets fixes only until 2027-03-07. The official .NET SDK covers v1 only, so
`ZernioPublisher` is a thin `HttpClient` over these routes.

| Purpose | Call | Notes |
|---|---|---|
| Auth | `Authorization: Bearer {API key}` | Base URL `https://api.zernio.com/v2` |
| Profile per tenant | `POST /profiles` `{name, externalId}` → `201 {id, ...}` | `externalId` = our tenant id. `409 profile_external_id_conflict` on a retry: reuse the existing profile. Sent with an `Idempotency-Key`. |
| Connect a network | `POST /connections` `{platform, profileId, redirectUrl, hostedSelection?}` → `{status, authUrl, ...}` | `hostedSelection: true` shows Zernio's own picker for Facebook Pages, LinkedIn organizations, boards and locations. The login link lasts 3 hours. |
| Linked accounts | `GET /accounts?profileId=&limit=100&cursor=` → `{data:[{id, platform, username, displayName, status}], pagination:{nextCursor, hasMore}}` | `status`: `connected`, `disconnected`, `parked`. |
| Publish | `POST /posts` `{content, platforms:[{platform, accountId}], mediaItems:[{type, url, mimeType}], publishNow:true, externalId}` + `Idempotency-Key` → `202` with the post (`id`) and a job | We always publish now; Hangfire owns scheduling. |
| Outcome | `GET /posts/{id}` → `platforms[]` legs: `status` (`pending`, `processing`, `uploading`, `published`, `failed`, `cancelled`), `platformPostId`, `platformPostUrl`, `error` | Mapped to Pending / Posted / Failed. |
| Delete | `DELETE /posts/{id}` (not published); `POST /posts/{id}/platform-deletions` (published, not used in Phase 1) | |
| Webhooks | Created with `POST /v2/webhooks`. Headers `webhook-id`, `webhook-timestamp`, `webhook-signature: v1,{base64 HMAC-SHA256 of "{id}.{timestamp}.{body}"}`; the `whsec_` secret is base64. Body: `{id, type, apiVersion: 2, createdAt, data:{object}}` | Events used: `post.published`, `post.partial`, `post.failed`, `account.connected`, `account.disconnected`. The handler also accepts v1 (`X-Zernio-Signature` hex HMAC of the body). It verifies, dedupes on the event id, and re-reads the post from the API instead of trusting the payload. |

Platform ids: `facebook`, `instagram`, `tiktok`, `twitter` (our `x`), `youtube`, `linkedin`,
`threads`, `bluesky`, `pinterest`, `reddit`, `googlebusiness`, `snapchat`.

## Setting up Zernio for production

1. Create an API key in the Zernio dashboard. Set it as `Zernio__ApiKey` on Railway.
2. Create the webhook with `POST https://api.zernio.com/v2/webhooks` (URL
   `https://{api host}/api/webhooks/zernio`, events above). Store the returned `whsec_` secret as
   `Zernio__WebhookSecret`.
3. Optional: brand the connect window once with `PUT /v1/connect/welcome-screen`.

## Not confirmed yet (check on the first real post)

- The exact media formats each network accepts through Zernio. We send JPEG/PNG originals and
  MP4/MOV videos by presigned R2 link (valid 6 hours); Zernio says it prepares media per platform.
- Whether v2 webhook payloads include `profiles[]` with our `externalId`. Account events fall back
  to matching Zernio's `profileId`, and the hub also re-syncs accounts when the client returns from
  the connect link, so a missed account webhook is not fatal.
