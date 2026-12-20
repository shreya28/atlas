# Implementation Status

_Last updated: 2026-12-20_

| Milestone | Status | Evidence |
|---|---|---|
| M0 Discovery & architecture | ✅ Complete (approved) | Docs and 10 ADRs in `docs/` |
| M1 Foundation & design system | ✅ Complete, with one open item (below) | Test runs listed under "M1 verification log" |
| M2 Auth & profiles | ✅ Complete | Test runs listed under "M2 verification log" |
| M3 Destinations | ⏭ Next | – |
| M4 – M14, AI-M1 – AI-M9 | ⏳ Not started | – |

## M2 verification log (2026-12-20, run on the development machine)

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **71 / 71 passed**: unit 25, architecture 8, integration 38. Integration runs against real PostGIS, Azurite and Mailpit containers and reads the real emails |
| EF model drift | `has-pending-model-changes` for `PlatformDbContext` and `IdentityModuleDbContext` | No pending changes (both now checked in CI) |
| Clean-database migrations | Integration fixture migrates a fresh container; `Atlas.MigrationService` against compose Postgres | Platform and identity migrations apply |
| Frontend lint / types / unit / build | `npm run lint`, `typecheck`, `test`, `build` | Clean; **18 / 18** Vitest |
| End-to-end | `npx playwright test`, 4 viewports, real API + Mailpit + Azurite | **188 passed, 4 skipped, 0 failed** (192 checks). Skips are by design: sidebar test below `lg`, drawer test above it. During the run the API logged no 500s and Postgres did not restart |
| Accessibility | axe WCAG 2.x A/AA on sign-in, sign-up, forgot password, privacy, profile and settings (signed in), both themes | No violations |

What the tests prove (selected):
- Register, confirm by the emailed link, sign in, session, sign out; links are single-use and tamper-proof.
- No account enumeration: register, forgot password and sign-in answer identically for known and unknown addresses; weak-password errors do not depend on whether the address exists.
- Lockout after 5 wrong passwords, even against the right one; a password reset lifts it.
- Session cookie is HttpOnly and SameSite=Lax; outside Development it is `__Host-` prefixed and Secure.
- Requests without the antiforgery token are refused; auth endpoints are rate limited (429).
- Changing the password or "sign out everywhere" ends other sessions (security stamp checked on every request in tests).
- **Cross-account isolation**: another user (or a guest) gets 404 for a private profile and its photo; `/me`, updates and the data export only ever touch the session's own account, even when another user's id is sent in the body.
- Avatars: type decided by content, not name; 5 MB cap; decompression-bomb guard; cropped to 512 px WebP; EXIF/GPS removed (checked byte-for-byte).
- Account deletion requires the password and removes the user, profile, preferences, consents and photo; an anonymous audit row remains.

### Fixed during M2 verification

- **Postgres crashed under parallel E2E load (compose only).** Postgres ran as PID 1 in its container and adopted the healthcheck's orphaned `pg_isready` when Docker killed a slow check; Postgres 18 treated that child's exit code 2 as a crashed backend and restarted all connections ("database system is in recovery mode"), which surfaced as API 500s. Fixed with `init: true` and an exec-form healthcheck in `compose.yaml`. Verified: no restarts in later runs.
- **Unhandled exceptions were not logged.** A 500 left no stack trace. `UnhandledExceptionLogger` now logs every unhandled exception with its trace id; requests the client abandoned are recorded as 499 at debug level, not as server errors.
- **Guest-redirect tests assumed a live API.** CI runs the browser tests without the API. There the account pages rightly show "Can’t check whether you’re signed in" instead of guessing; the tests now assert that state when the API is down (no API: 146 passed, 46 skipped with a stated reason, 0 failed).
- **Stale variable names** in `.env.example` (`Email__SmtpHost`, `App__PublicBaseUrl`) corrected to the names the code reads.

### Known limits (by design, tracked)

- Under the full parallel E2E load on this machine, one Azurite blob health check timed out (14.7 s) and was reported unhealthy once; no user request failed. Local emulator latency, kept on watch for M13 performance work.

- Account emails are queued in memory with retries (1 s, 5 s, 20 s). An email queued when the API crashes is lost; the person can ask for another link. Durable delivery through the outbox arrives in M13.
- `home_city` is free text until destinations exist (M3).
- The privacy notice and terms are a **draft** marked as such on the page, with a `[CONFIRM: grievance officer]` placeholder. They need legal review before public launch.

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
