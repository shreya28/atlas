# ATLAS Development Roadmap

Every milestone ends at a **checkpoint**: builds green, tests run with the results recorded in IMPLEMENTATION_STATUS.md, a report to the product owner, and **a stop until approval**. The AI milestones (AI-M1…M9) are slotted where the product needs them, and each one is its own checkpoint.

## Sequence

| # | Milestone | Depends on | Checkpoint evidence |
|---|---|---|---|
| **M0** | Discovery & architecture | – | These docs, ADRs, environment assessment. *(done, awaiting approval)* |
| **M1** | Foundation & design system | M0 | `dotnet build` + `npm run build` with no errors; DB connects; first migration applies on a clean DB; health endpoint; the SPA calls the API (`/api/v1/meta`); light/dark themes; nav responsive at 375/768/1280/1536 px (Playwright screenshots); zero console errors; CI workflow green |
| **M2** | Authentication & profiles | M1 | Register → verify email (Mailpit) → login → logout → reset password; lockout; cookie flags verified; profile + avatar upload; preferences; route guards; **cross-account isolation tests** |
| **M3** | Destination discovery | M2 | Seeded curated catalogue with attribution; search (FTS + trigram), filters (budget/location/activity/season), keyset pagination, detail pages, favourites, collections; query plans checked |
| **M4** | Interactive map | M3 | MapLibre world map, markers + clustering, nearby attractions via PostGIS `ST_DWithin` (tested with known distances), saved and visited layers, filters, route lines; frame-rate and payload checks |
| **M5** | My Trips | M3 | Full trip lifecycle CRUD, days and activities (reorder), stays and transport, documents (private blob), packing, reminders, upcoming and past; relationship and cascade tests |
| **AI-M1** | Gateway contracts, registry, config, policy engine | M5 | Fake-provider routing tests; data-class policy tests |
| **AI-M2** | Gemini adapter | AI-M1 | Error-taxonomy tests (recorded responses); live smoke test when a key is present |
| **AI-M3** | OpenRouter adapter (free models only) | AI-M1 | Same matrix + the free-only guard |
| **AI-M4** | Ollama adapter + local embeddings | AI-M1 | Testcontainers Ollama with a tiny model |
| **AI-M6** | Routing, fallback, circuit breaker, quotas, dedup | AI-M2…M4 | **Fault-injection suite** (timeout, 429, quota, malformed, outage) |
| **M6** | AI Trip Planner (product) | AI-M6 | Preference form + chat UI; structured itinerary; grounding; budget estimates; conversational edits as operations with a diff view; save, edit, reload; usage tracking; graceful degradation shown in the UI; ≥ 5 scenario tests |
| **AI-M5** | Grok adapter (stays disabled) | AI-M6 | Guard tests: cannot be enabled without an allowance or budget |
| **M7** | Group travel & real-time | M5 | Invitations, roles, shared itinerary, votes, discussions, shared lists, SignalR live updates, notifications; **two-browser Playwright test**; concurrency conflict test; access-restriction tests |
| **M8** | Budget & expenses | M7 | Budgets, expenses, 4 split methods, balances, minimal-transfer settlements, FX (ECB), charts, alerts, CSV/PDF export; **property-based tests: settlements always sum to zero**, rounding edge cases |
| **M9** | Travel journal & media | M5 | Journals, entries, image and video upload via SAS, validation (magic bytes, size), EXIF GPS stripping, thumbnails, albums, location tags, timeline, visibility; permission tests |
| **AI-M7** | RAG ingestion & hybrid retrieval | AI-M4, M9 | Recall@k baseline; isolation test; re-embed test; "search my memories" |
| **M10** | Social community | M9 | Profiles, follows, posts, comments, likes, bookmarks, collections, shared itinerary snapshots, reporting, moderation queue; feed keyset perf test; **privacy tests (no private trip leakage)** |
| **M11** | Travel intelligence | M5 | Weather, FX, distance and time estimates, seasonal tips, advisories (linked), notifications; tests for provider-down, stale-data labelling and cache fallback. Flight status only if a viable free provider exists (otherwise documented as not implemented) |
| **AI-M8** | Multi-agent orchestration | AI-M7, M11 | Bounded workflows; parallel fan-out; tool allow-lists; confirmation gates; limits enforced |
| **M12** | Statistics & achievements | M5, M9 | Stats reconcile with source records (test); achievements engine; annual recap; timeline; analytics dashboard |
| **AI-M9** | AI evaluation & observability dashboard | AI-M8 | Admin-only dashboard; metrics reconcile with usage records; nightly eval harness |
| **M13** | Production engineering | all | Docker images, one-server setup for any host, HTTPS, durable email, monitoring and alerts, encrypted backups with a tested restore, vulnerability scan, all tested together in CI. No Azure and no Redis: [ADR-0011](adr/0011-one-server.md) |
| **M14** | Performance & final quality | M13 | k6 load tests (measured P50/P95/P99, RPS), query and index review, Lighthouse + axe accessibility, responsive matrix, security review (OWASP ASVS L1 checklist), dependency audit, full E2E regression, final engineering report. **No fabricated numbers** |

## Milestone 1 detail (next, on approval)

1. Install the .NET SDK 10.0.405 (needs your OK, see the risks) and confirm Docker Desktop is running.
2. Solution skeleton: `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `Atlas.slnx`, the projects from ARCHITECTURE §5 (modules as empty shells with registration only).
3. Aspire AppHost: Postgres (pinned PostGIS image), Redis, Azurite, Mailpit; ServiceDefaults with OTel and health checks.
4. `platform` schema + first migration (outbox, idempotency keys, audit), proving the migration pipeline end to end.
5. API host: ProblemDetails, versioning, OpenAPI + Scalar UI, Serilog with redaction, security headers, rate limiter, health endpoints, `/api/v1/meta`.
6. Architecture tests + one integration test on Testcontainers.
7. Frontend: Vite + React + TS + Tailwind v4 tokens (light/dark), typography (self-hosted serif + sans), shadcn primitives restyled, Motion presets, app shell (sidebar groups exactly as in the brief, header, ⌘K global search palette, notifications popover, profile menu, theme toggle), landing page, responsive behaviour (sidebar → drawer + bottom bar on mobile).
8. Every nav item routes to a real page. Modules not yet built show a designed "coming in milestone N" state with no fake controls (Rule 4).
9. Playwright smoke tests (nav, themes, viewports, console-error guard) + GitHub Actions CI.
10. Verify, update docs, report, **stop**.

## Definition of done (every milestone)

Backend compiles with no warnings in src · frontend production build + typecheck + lint pass · migrations apply on a clean DB · relevant unit, integration and E2E tests pass, **with the output captured** · no console errors on touched pages · loading, empty, error and success states present · responsive at 4 breakpoints · isolation and authorization tests for any user-owned data · docs + CHANGELOG + IMPLEMENTATION_STATUS updated · committed on a feature branch and merged to `main` only when green.
