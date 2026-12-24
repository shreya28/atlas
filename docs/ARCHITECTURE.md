# ATLAS Architecture

## 1. Style: modular monolith with Clean Architecture

One deployable ASP.NET Core application made of **independent modules**. Each module owns its domain, use cases, persistence and endpoints. Modules talk to each other only through **public contracts** (interfaces and integration events), never through each other's internals or tables. This keeps the option of extracting a service later without paying the cost of distribution now (ADR-0001).

```mermaid
flowchart LR
  subgraph Client
    WEB[atlas-web<br/>React SPA]
  end
  subgraph Host["Atlas.Api (single process)"]
    direction TB
    EP[HTTP endpoints · SignalR hubs]
    subgraph Modules
      ID[Identity]
      DS[Destinations]
      TR[Trips]
      EX[Expenses]
      MEM[Memories]
      COM[Community]
      NOT[Notifications]
      TI[TravelIntelligence]
      AIM[AI Planner]
    end
    GW[Atlas.AI Gateway]
    SK[SharedKernel / BuildingBlocks]
  end
  PG[(PostgreSQL 18<br/>PostGIS · pgvector)]
  BL[(Uploaded files<br/>Azurite in dev, a folder in production)]
  EXT[External APIs<br/>weather · FX · geo · LLMs]
  WEB -- HTTPS + cookies --> EP
  WEB <-- WebSocket --> EP
  EP --> Modules
  AIM --> GW
  GW --> EXT
  TI --> EXT
  Modules --> PG
  MEM --> BL
```

## 2. Layering inside every module

```
Atlas.Modules.<Name>/
  Domain/          entities, value objects, domain events, invariants (no framework deps)
  Application/     commands, queries, handlers, validators, DTOs, ports (interfaces)
  Infrastructure/  EF Core DbContext + configurations, repositories, provider adapters
  Endpoints/       minimal-API route groups mapping HTTP <-> commands/queries
  Contracts/       the ONLY public surface: integration events + query interfaces other modules may call
  <Name>Module.cs  registration: services, DbContext, endpoints, permissions
```

The dependency rule is Domain ← Application ← Infrastructure/Endpoints. Every type except `Contracts/*` and the module entry point is `internal`, so the boundaries are enforced by the compiler. `Atlas.ArchitectureTests` also checks them in CI:

- No module references another module's assembly other than its `.Contracts` namespace.
- Domain has no references to EF Core, ASP.NET Core or Infrastructure.
- Endpoints never use a `DbContext` directly. Controllers and endpoints hold no business logic.
- Entities never appear in endpoint signatures (DTOs only).

One project per module (with folders) rather than four projects per module: this keeps the solution navigable (≈ 15 projects instead of 40+), and `internal` gives the same protection. ADR-0002.

## 3. Cross-cutting building blocks (`Atlas.SharedKernel`)

- `Entity<TId>`, `AggregateRoot`, `ValueObject`, domain-event base types
- `Result<T>` / `Error` types, so ordinary failures are not exceptions, and a mapping to RFC 9457 `ProblemDetails`
- Strongly typed IDs (`TripId`, `UserId` … wrapping a `Guid` v7)
- `Money` (decimal amount + ISO-4217 currency, no implicit cross-currency maths)
- The `ICommand/IQuery` dispatcher with pipeline behaviours: logging → validation → authorization → unit-of-work/transaction (ADR-0004)
- `IClock` (UTC only), `ICurrentUser`, `IPermissionService`
- Outbox for integration events (ADR-0003)

## 4. Module catalogue and ownership

| Module | Owns (aggregate roots) | Milestone |
|---|---|---|
| Identity | User, UserProfile, UserPreferences, sessions, roles | M2 |
| Destinations | Country, Region, City, Destination, Attraction, Category, Review, Favourite, Collection | M3–M4 |
| Trips | Trip (+ members, destinations, days, activities, documents, packing, invitations, ideas, messages) | M5, M7 |
| AI Planner | AIConversation, GeneratedItinerary, AIUsageRecord | M6 + AI-M1…M9 |
| Expenses | TripLedger (currency, budget), Expense (+ shares), Settlement, CurrencyRate. Reads trips through `ITripDirectory`; is told about deleted trips through `ITripDataOwner` | M8 |
| Memories | Journal, JournalEntry, MediaItem, Album. Reads trips through `ITripDirectory`; is told about deleted trips through `ITripDataOwner` and then makes what was shared private | M9 |
| Community | Post, Comment, Like, Bookmark, Follow, Report, public Collection | M10 |
| TravelIntelligence | Forecast, AdvicePage, TripNotice. Reads places through `IPlaceDirectory` and trips about to start through `ITripDirectory`. Exchange rates stay in Expenses | M11 |
| Statistics | No tables. Counts trips, places and memories on each request, through `ITripHistory`, `IPlaceHistory` and `IMemoryCounts`; achievements and the annual recap come from the same count | M12 |
| Notifications | Notification | M7 onward |

Cross-module rules:

- **Reads:** a module calls another module's query contract (e.g. `ITripAccessQuery.CanView(userId, tripId)`) and never its tables.
- **Writes:** integration events through the outbox.

## 5. Repository layout

```
ATLAS/
  src/
    Atlas.Api/                    host: Program.cs, auth, rate limiting, OpenAPI, hubs, health
    Atlas.AppHost/                .NET Aspire orchestration (dev)
    Atlas.ServiceDefaults/        OpenTelemetry, health checks, resilience defaults
    Atlas.SharedKernel/           building blocks (above)
    Atlas.Infrastructure/         EF Core/Npgsql setup, interceptors, platform schema (outbox, audit, idempotency), migrations
    Atlas.MigrationService/       one-shot worker that applies migrations before the API starts
    Atlas.AI/                     AI Gateway (see AI_ARCHITECTURE.md)
      Gateway/ Providers/{Gemini,OpenRouter,Ollama,Grok}/ Routing/ Fallback/
      QuotaManagement/ UsageTracking/ Retrieval/ Agents/ Evaluation/ Observability/ Contracts/
    Modules/
      Atlas.Modules.Identity/
      Atlas.Modules.Destinations/
      Atlas.Modules.Trips/
      Atlas.Modules.Planner/
      Atlas.Modules.Expenses/
      Atlas.Modules.Memories/
      Atlas.Modules.Community/
      Atlas.Modules.TravelIntelligence/
      Atlas.Modules.Statistics/
      Atlas.Modules.Notifications/
  tests/
    Atlas.UnitTests/              domain + application logic (fast, no I/O)
    Atlas.IntegrationTests/       API + real Postgres via Testcontainers
    Atlas.ArchitectureTests/      boundary rules
  frontend/atlas-web/             React SPA
    src/app/ (router, providers)  src/features/<module>/  src/components/ui/ (shadcn, restyled)
    src/design/ (tokens, typography, motion presets)  src/lib/ (api client, query keys)  e2e/ (Playwright)
  infrastructure/
    docker/                       compose.yaml (profiles: core, ai, observability), Postgres init SQL
    production/                   One server with Docker: images, HTTPS, monitoring, backups (M13)
  docs/                           this documentation + adr/
  .github/workflows/              CI (M1 onward, full pipeline at M13)
  .env.example  Directory.Build.props  Directory.Packages.props  global.json  Atlas.slnx
```

Module projects are created when their milestone starts, not up front (ADR-0002), so an empty project never pretends a feature exists. As of M1 the `Modules/` folder is empty.

NuGet versions are managed centrally in `Directory.Packages.props`. `global.json` pins SDK 10.0.405 (with `rollForward: latestPatch`). Nullable reference types and `TreatWarningsAsErrors` are on for the src projects.

## 6. Frontend architecture

- **Routing:** React Router (data mode). Routes are lazy-loaded per feature. Public routes cover landing, discovery and public profiles; app routes sit behind an auth guard backed by `/api/v1/me`.
- **Server state:** TanStack Query owns all server data. Query keys come from a factory per feature. Mutations use optimistic updates only where a rollback is defined.
- **Forms:** React Hook Form + Zod. The Zod schemas mirror the backend validators, and the backend is the authority.
- **API client:** typed client generated from the OpenAPI document (`openapi-typescript` + a thin fetch wrapper) with `credentials: 'include'`, so the contracts cannot drift.
- **Design system:** Tailwind v4 `@theme` tokens (colour, type scale, spacing, radius, elevation, motion durations) defined once in `src/design/tokens.css`, with light and dark tokens designed separately (§ SYSTEM_DESIGN 8). shadcn/ui primitives (Radix) are restyled to the tokens. No ad-hoc hex values in components (lint rule).
- **Motion:** shared Motion presets (`fadeRise`, `cardHover`, `pageTransition`) that respect `prefers-reduced-motion`.
- **Maps:** a single `<AtlasMap>` wrapper around MapLibre, lazy-loaded.

## 7. Key architectural decisions

| ADR | Decision |
|---|---|
| [0001](adr/0001-modular-monolith.md) | Modular monolith, no microservices |
| [0002](adr/0002-one-project-per-module.md) | One project per module, `internal` by default |
| [0003](adr/0003-postgres-schemas-and-outbox.md) | One database, one schema and one DbContext per module, plus an outbox |
| [0004](adr/0004-in-house-dispatcher.md) | Small in-house CQRS dispatcher instead of MediatR |
| [0005](adr/0005-ai-stack.md) | Microsoft.Extensions.AI behind our own AI Gateway; own bounded workflows instead of Agent Framework |
| [0006](adr/0006-dotnet-rag-pipeline.md) | Retrieval pipeline in .NET on Postgres (FTS + pgvector) |
| [0007](adr/0007-maplibre.md) | MapLibre GL + free vector tiles |
| [0008](adr/0008-cookie-auth.md) | ASP.NET Core Identity with HttpOnly cookie sessions |
| [0009](adr/0009-frontend-stack.md) | Frontend stack and npm |
| [0010](adr/0010-testing-libraries.md) | xUnit v3, AwesomeAssertions, Testcontainers, Playwright |
