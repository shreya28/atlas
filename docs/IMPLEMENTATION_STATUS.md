# Implementation Status

_Last updated: 2026-12-20_

| Milestone | Status | Evidence |
|---|---|---|
| M0 Discovery & architecture | ✅ Complete (approved) | Docs and 10 ADRs in `docs/` |
| M1 Foundation & design system | ✅ Complete, with one open item (below) | Test runs listed under "M1 verification log" |
| M2 Auth & profiles | ⏭ Next | – |
| M3 – M14, AI-M1 – AI-M9 | ⏳ Not started | – |

## M1 verification log (2026-12-20, run on the development machine)

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **17 / 17 passed**: unit 5, architecture 4, integration 8 (against a real `postgis/postgis:18-3.6` container via Testcontainers) |
| EF model drift | `dotnet ef migrations has-pending-model-changes` | No pending changes |
| Frontend lint | `npm run lint` (oxlint) | Clean |
| Frontend types | `npm run typecheck` | Clean |
| Frontend unit | `npm test` (Vitest) | **8 / 8 passed** (search ranking, API client) |
| Frontend build | `npm run build` | OK; largest chunk is react at 98 KB gzip; no size warning |
| End-to-end | `npx playwright test` on 4 viewports (1440, 1280, 820 touch, Pixel 7) | **148 passed, 4 skipped, 0 failed**, run while the real API was up. The 4 skips are by design: the sidebar test does not apply below `lg`, the drawer test does not apply above it |
| Accessibility | axe WCAG 2.x A/AA on `/`, `/discover`, `/settings`, both themes, all viewports | No violations (part of the E2E run) |
| Live stack | Compose Postgres, then `Atlas.MigrationService`, then `Atlas.Api` | Migration applied (4 platform tables). `GET /api/v1/meta` returns `database: "connected"`. `/health/ready` returns 200. Security headers present. Unknown route returns ProblemDetails with traceId. 650 rapid requests to `/api/v1/meta` returned 596 × 200 and 54 × 429. The limit is 600 per IP per minute, and 4 requests made just before in the same window account for the difference |
| Compose file | `docker compose config` | Valid |

### Fixed during M1 verification

- **Search ranking.** "budget" opened Destinations, because cmdk's fuzzy match weighed descriptions as heavily as names. Ranking is now our own (`search-ranking.ts`, unit-tested): name prefix, then word start, then substring, then description.
- **Contrast.** `--ink-faint` (light) was 4.2:1 on surface. Darkened from #7a7164 to #6b6255; now passes AA.
- **OpenAPI.** The document listed `/api/v{version}/meta`. Now generated per version with `Asp.Versioning.OpenApi`, so it lists `/api/v1/meta`. An integration test pins this.
- **E2E console guard.** This guard fails any test that logs a browser error. It now ignores the browser's "failed to load resource" line only for `/api` and `/health` calls, and only when the API is down or a test deliberately breaks it. The UI's error state is asserted on its own.

### Open item (needs the product owner)

- **Aspire AppHost run.** `Atlas.AppHost` builds, but on first run Aspire asks Windows to trust the ASP.NET Core development certificate. A system security dialog appears. The run waits there until someone answers it. That choice is yours, so it was not clicked. To finish this check, run `dotnet dev-certs https --trust`, accept the prompt, then run `dotnet run --project src/Atlas.AppHost`. The individual services are proven above without Aspire.

## M0 verification log

- Repository was new and empty, so there was no existing code to preserve.
- Toolchain checked with live commands. .NET SDK 10.0.405 has since been installed per-user at `%USERPROFILE%\.dotnet`; no admin rights are needed.

## Needed from the product owner later

1. Gemini and OpenRouter API keys (AI-M2 / AI-M3). Store them in user-secrets, never in the repository.
2. An Azure subscription and cost approval before any deployment (M13).
3. Grok stays disabled unless a free allowance or an approved budget exists.
