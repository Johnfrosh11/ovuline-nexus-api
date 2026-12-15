# Nexus API

ASP.NET Core API for the Nexus multi-tenant platform (first tenant: Ovuline Nexus).

## Branches

| Branch | Purpose |
| --- | --- |
| `project_setup` | Solution layout, project files, tooling, CI and deploy config. No feature code. |
| `staging` | Where features are built and tested. Deploys to the staging environment. |
| `main` | Production. Changes arrive only by merging `staging` once tested. |

Feature work branches from `staging` and merges back into it; `staging` merges into `main` to release.

## Layout

```
src/
  Nexus.Domain/          entities and rules, no dependencies
    Auditing/ Billing/ Common/ Identity/ Media/ Posts/ Site/ Social/ Tenants/
  Nexus.Application/     use cases and ports (interfaces for storage, email, jobs, social)
    Abstractions/ Auth/ Common/ Media/ Posts/ Site/ Social/
  Nexus.Infrastructure/  EF Core (Npgsql), R2, Resend, Hangfire, NetVips (libvips), Zernio adapters
    Email/ Images/ Jobs/ Persistence/Migrations/ Seeding/ Social/{Zernio,Fake}/ Storage/ Tenancy/
  Nexus.Api/             HTTP host: endpoints, auth, tenant resolution, error handling
    Auth/ Endpoints/ Infrastructure/ Tenancy/
tests/
  Nexus.UnitTests/
  Nexus.IntegrationTests/   real Postgres, one database per test class
docs/
  plans/                 phase plans and decisions
  integrations/          provider notes (Zernio v2)
```

## Tooling

- .NET 10 SDK (`Directory.Build.props`: nullable on, warnings are errors).
- `dotnet tool restore` for `dotnet-ef`.
- `dotnet build`, `dotnet test`.
- `Dockerfile` + `railway.json` deploy to Railway; `GET /health` is the health check.
- `.github/workflows/ci.yml` builds and tests on every push.
- Settings for each environment are listed in `.env.example`.
