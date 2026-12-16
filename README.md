# MawidFlow

Single-tenant, white-label, bilingual (**Arabic RTL / English LTR**) appointment booking and front-desk operations portal designed for \$0 hosting.

> **Current Status:** Phase 0 (Bootstrap, Modular Monolith, PostgreSQL Schema & Infrastructure) is complete — see [BIG_PLAN.md](BIG_PLAN.md).

## Architecture

MawidFlow is structured as a **.NET 10 Modular Monolith** paired with a standalone **React 19 + Vite** SPA and a **Cloudflare Pages Function** same-origin API proxy:

- `src/MawidFlow.Domain` — BCL-only domain entities, enums, value helpers (`Guid.CreateVersion7()`), and domain errors.
- `src/MawidFlow.Application` — Application options (`MawidFlowOptions`) and ports (`IAppDbContext`, `ICurrentUser`, `IEmailSender`, `INotificationQueue`, `IPaymentGateway`, `ITimeZoneValidator`), referencing `Domain` only.
- `src/MawidFlow.Infrastructure` — EF Core 10 + Npgsql `AppDbContext`, ASP.NET Core Identity, PostgreSQL `InitialCreate` migration, `SlowTransactionInterceptor`, `DatabaseHealthCheck`, and `TimeZoneStartupValidator`.
- `src/MawidFlow.Api` — ASP.NET Core Minimal APIs, Serilog PII masking, RFC 9457 `GlobalExceptionHandler`, `GET /health`, and Workstation GC / `DOTNET_GCHeapHardLimit` (`180 MB`) configuration.
- `tests/MawidFlow.UnitTests` — Architecture boundary (`NFR-027`), domain contract, Serilog PII masking (`NFR-019`), slow-transaction, and timezone validation tests.
- `tests/MawidFlow.IntegrationTests` — Real PostgreSQL 16+ integration harness (`PostgresTestFixture`, `MawidFlowWebApplicationFactory`) verifying `EX_Appointments_Provider_NoOverlap` (`23P01`), `/health`, startup timezone validation, and Production `ProblemDetails`.
- `web/` — React 19 + TypeScript + Vite + Tailwind CSS v3.4 SPA using logical RTL/LTR CSS utilities (`ms-*`, `me-*`, `text-start`, etc.) and `web/functions/api/[[path]].ts` same-origin proxy.

## Tech Stack & Key Invariants

- **Backend:** .NET 10 LTS (`10.0.303`, C# 14), ASP.NET Core Minimal APIs, EF Core 10 + Npgsql, FluentValidation, Serilog, xUnit.
- **Database:** PostgreSQL 16+ with `btree_gist` exclusion constraint (`EX_Appointments_Provider_NoOverlap`) for double-booking prevention and `xmin` (`RowVersion`) for optimistic concurrency.
- **Frontend:** React 19, TypeScript, Vite, Tailwind CSS v3.4, TanStack Query, `i18next` / `react-i18next`.
- **Proxy:** Cloudflare Pages Function (`web/functions/api/[[path]].ts`) forwarding `/api/*` with `X-MWF-Proxy-Secret` and `X-Forwarded-For` while preserving `Set-Cookie`.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/) (`10.0.303` pinned in `global.json`)
- `dotnet-ef` CLI tool (`10.x`)
- PostgreSQL 16+
- Node.js 24+ and npm

## Quick Start & Verification

### Backend

```powershell
# Build solution
dotnet build MawidFlow.sln

# Run unit tests
dotnet test tests/MawidFlow.UnitTests

# Check EF Core model/migration sync
dotnet ef migrations has-pending-model-changes --project src/MawidFlow.Infrastructure --startup-project src/MawidFlow.Api

# Run PostgreSQL integration tests (creates & drops an isolated test database)
$env:MAWIDFLOW_TEST_POSTGRES = "Host=localhost;Port=5432;Username=postgres;Password=YOUR_PASSWORD;Database=postgres"
dotnet test tests/MawidFlow.IntegrationTests
```

To run the API locally, configure `ConnectionStrings:Default` (and `ConnectionStrings:Migrations`) in `appsettings.Development.json` or user secrets, then:

```powershell
dotnet run --project src/MawidFlow.Api
# Health check: GET /health
```

### Frontend (`web/`)

```powershell
cd web
npm ci
npm run dev        # Vite dev server
npm run build      # Production bundle
npm run typecheck  # App TypeScript check
npx tsc -p functions/tsconfig.json --noEmit  # Cloudflare Pages Function check
```