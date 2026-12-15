# Ovuline Nexus — API

ASP.NET Core 10 API for the multi-tenant website and social posting platform. Tenant #1 is
Ovuline Nexus. Scope: [the scope doc](https://claude.ai/artifact/2pku3fb1HsEpCYYo1cERdh).
Plan for this phase: [docs/plans/2026-12-15-phase-1.md](docs/plans/2026-12-15-phase-1.md).

The frontend lives in the `ovuline-nexus-web` repo and calls this API from its server.

## Branches

| Branch | Purpose |
| --- | --- |
| `project_setup` | Solution layout, project files, tooling, CI and deploy config. No feature code. |
| `staging` | Where features are built and tested. Deploys to the staging environment. |
| `main` | Production. Changes arrive only by merging `staging` once tested. |

Feature work branches from `staging` and merges back into it; `staging` merges into `main` to release.

## Layout

```
src/Nexus.Domain          entities and enums
src/Nexus.Application     use cases and ports (ISocialPublisher, IMediaStorage, IEmailSender, ...)
src/Nexus.Infrastructure  EF Core + Npgsql, tenant filter, Zernio, R2, Resend, Hangfire, NetVips (libvips)
src/Nexus.Api             minimal API endpoints, JWT, tenant middleware, OpenAPI
tests/                    unit tests and integration tests against real PostgreSQL
```

## How tenancy works

- Every tenant-owned table has `TenantId`. `NexusDbContext` adds a global query filter on it, and
  with no tenant set the filter matches nothing (fails closed).
- `SaveChanges` stamps `TenantId` on new rows and throws on any write to another tenant's rows,
  or to tenant rows when no tenant is set.
- The Next.js server sends `X-Tenant-Host` (the visitor's host). The API maps it to a tenant by
  custom domain or `{slug}.{Platform:RootDomain}`. Hub requests carry a JWT with `tenant_id`; if the
  host names another tenant the request gets 403.
- Background jobs carry the tenant id and set it before doing anything.

`tests/Nexus.IntegrationTests/TenantIsolationTests.cs` proves these rules against PostgreSQL.

## Run locally

Needs the .NET 10 SDK and PostgreSQL (defaults: `localhost:5432`, `postgres`/`postgres`).

```bash
dotnet tool restore
dotnet run --project src/Nexus.Api --launch-profile http   # http://localhost:5080
```

Development settings (`appsettings.Development.json`) migrate and seed the database, store media
on disk under `.media/`, log emails instead of sending them, and use a fake posting provider:
"Connect" links the account at once, and posts report as posted (text containing `#fail` fails
on one network). Sign in on the frontend as `owner@ovulinenexus.test` / `change-me-please`.

- OpenAPI: http://localhost:5080/openapi/v1.json
- Hangfire dashboard (development only): http://localhost:5080/hangfire

## Tests

```bash
dotnet test        # integration tests create and drop their own database
```

Set `NEXUS_TEST_POSTGRES` to use another server.

## Migrations

```bash
dotnet ef migrations add <Name> -p src/Nexus.Infrastructure -s src/Nexus.Api -o Persistence/Migrations
```

The API applies migrations at startup (`Database:MigrateOnStartup`, on by default; one instance).

## Deploy to Railway

1. Create a Railway service from this repo; it builds the `Dockerfile` (`railway.json`).
2. Set the variables in [.env.example](.env.example). `DATABASE_URL` can be Neon's
   `postgresql://...` URL as is.
3. First deploy: `Seed__Enabled=true` with `Seed__OwnerEmail` and `Seed__ContactEmail`; set it back
   to `false` afterwards. The owner sets her password with "Forgot password" on the hub.
4. Cloudflare R2: one bucket with a custom domain for public reads (`Storage__R2__PublicBaseUrl`)
   and a CORS rule allowing `PUT` from the tenant site origins, since browsers upload directly.
5. Zernio: see [docs/integrations/zernio-v2.md](docs/integrations/zernio-v2.md).
6. Resend: verify the sending domain and set `Email__From` on it.

## Endpoints (Phase 1)

| Area | Routes |
|---|---|
| Public site | `GET /api/public/site`, `POST /api/public/contact` |
| Auth | `POST /api/auth/login`, `POST /api/auth/password-reset/request`, `POST /api/auth/password-reset/confirm`, `GET /api/auth/me` |
| Hub: site | `GET /api/hub/site/theme`, `GET\|PUT /api/hub/site/branding`, `GET /api/hub/site/sections`, `PUT /api/hub/site/sections/{page}/{section}` |
| Hub: services | `GET\|POST /api/hub/services`, `PUT\|DELETE /api/hub/services/{id}` |
| Hub: media | `GET /api/hub/media`, `POST /api/hub/media/uploads`, `POST /api/hub/media/{id}/complete`, `PUT\|DELETE /api/hub/media/{id}` |
| Hub: social | `GET /api/hub/social/channels`, `PUT /api/hub/social/channels/{platform}`, `POST /api/hub/social/channels/{platform}/connect`, `POST /api/hub/social/sync` |
| Hub: posts | `GET\|POST /api/hub/posts`, `GET\|DELETE /api/hub/posts/{id}`, `POST /api/hub/posts/check`, `POST /api/hub/posts/media-uploads` |
| Webhooks | `POST /api/webhooks/zernio` |
| Ops | `GET /health`, `GET /openapi/v1.json` |

Phase 2 (not here yet): super-admin panel, Paystack billing and plan limits. Their tables exist.
