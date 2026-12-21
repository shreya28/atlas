# Implementation Status

_Last updated: 2026-12-21_

| Milestone | Status | Evidence |
|---|---|---|
| M0 Discovery & architecture | ✅ Complete (approved) | Docs and 10 ADRs in `docs/` |
| M1 Foundation & design system | ✅ Complete, with one open item (below) | Test runs listed under "M1 verification log" |
| M2 Auth & profiles | ✅ Complete | Test runs listed under "M2 verification log" |
| M3 Destinations | ✅ Complete | Technical and feature audits under "M3 verification log" |
| M4 Maps & places | ⏭ Next | – |
| M5 – M14, AI-M1 – AI-M9 | ⏳ Not started | – |

## M3 verification log (2026-12-21, run on the development machine)

### Technical audit

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (Debug and Release, warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **122 / 122 passed** (unit, architecture, integration). Integration runs against real PostGIS, Azurite and Mailpit containers; 0 error lines in the test-host log |
| EF model drift | `has-pending-model-changes` for Platform, Identity and **Destinations** | No pending changes; the Destinations check is now in CI |
| Clean-database migrations | Integration fixture migrates a fresh container; `Atlas.MigrationService` against compose Postgres | All three migrate; seeder reports "67 places"; a second run changes nothing (tested) |
| Query plans | Integration test runs `EXPLAIN` for each search shape with `enable_seqscan=off` and asserts the index used | Full-text GIN, trigram GIN, `styles` GIN, `best_months` GIN and the GiST location index (nearby, KNN) are each used |
| Frontend lint / types / unit / build | `npm run lint`, `tsc -b`, `vitest run`, `npm run build` | Clean; **29 / 29** Vitest |
| End-to-end (API up) | `npx playwright test --workers=4`, 4 viewports, real API + Mailpit + Azurite | **228 passed, 4 skipped by design, 0 failed.** In the full run 4 laptop tests failed while the local Azurite emulator stalled for ~25 s (API log: blob health check 23–26 s); the same 4 passed on rerun. At 9 workers the machine is too loaded for the 15 s waits; 4 workers is the local setting |
| End-to-end (API down, as in CI) | same, API stopped | **154 passed, 78 skipped with a stated reason, 0 failed** |
| Accessibility | axe WCAG 2.x A/AA on Discover, Destinations (filtered), a place page, Bucket list (signed in) and the collection dialog, both themes, 4 viewports | No violations |
| Console | E2E fixture fails any test with a browser console error | None |

Security review:
- Catalogue SQL is built from fixed fragments; every user value is a Npgsql parameter. `LIKE` input is escaped (`EscapeLike`, unit tested). Text is capped at 100 characters, styles at 5, page size at 60.
- Keyset cursors carry the sort and a filter fingerprint; a cursor from another search, or a tampered one, is a `400`, never a wrong page.
- Saved places and collections are always filtered by the session user id. Another person’s collection id answers `404 collections.not_found` on every route (read, rename, delete, add, remove), so ids cannot be probed. Guests get `401`.
- Limits: 500 saved places, 50 collections, 200 places per collection; names 60 and descriptions 280 characters.
- DPDP: saved places and collections appear in "Download my data" (`savedInOtherAreas.bucketList`) and are erased before the account is deleted (tested). Modules contribute through `IPersonalDataContributor`, so Identity does not depend on Destinations (architecture test).
- No new secrets, keys or third-party calls at runtime. Wikidata is used only by the offline seed tool.

### Feature audit

Checked in the browser and by E2E on desktop 1440, laptop 1280, tablet 820 and mobile (Pixel 7):

| Page | Loading | Empty | Error | Success |
|---|---|---|---|---|
| Discover | card and continent skeletons | "Nothing in the catalogue fits this yet"; style rows fall back to the style without the month, and say so | per-row error with Try again | in-season row, style rows (signed in) or "Easy on the budget", next month, continents |
| Destinations | skeleton grid, spinner in the search box, "Searching…" | "No places match" with clear | error with Try again (tested by aborting the request); "Show more" errors keep the loaded results | typo-tolerant search, filters kept in the URL (survive reload), style chips, Show more (keyset) |
| Place page | skeleton | "We couldn’t find that place" + search link (404 shown at once, no retries) | error with Try again | season strip, budget, styles, currency, save, add to collection, nearest places in the person’s km/mi, sources with Wikidata link |
| Bucket list | skeletons | "Nothing saved yet", "No collections yet" | per-section error with Try again | saved grid, collections with previews, create form |
| Collection | skeleton | "No places in this collection yet" | "We couldn’t find that collection" for unknown or another person’s id | rename, delete (saved places kept), remove a place |

Found and fixed during the audit:
- **Search box lost typing while results loaded.** The debounce restarted on every re-render, so a fast typist’s last letters could be dropped. It now depends only on the text (`useEffectEvent`) and clearing applies at once.
- **"Not found" took ~7 s to appear.** Queries retried every error three times. Client errors (4xx) are no longer retried; network and server errors are retried twice (`shouldRetry`, unit tested).
- **Saved-places list crashed** (country not loaded by a projection). Fixed with an explicit include; covered by the integration test.
- **Test host logged "data_protection_keys does not exist"** at start-up. Migrations now run before the host starts.
- Render-time `new Date()` calls moved into `useCurrentMonth()` (lint: react purity).

### Deviations from the M0 design (deliberate)

- Trip styles are a `text[]` column checked against a fixed list, not `categories` tables. Ten styles do not need joins; revisit if editors need to add styles.
- Regions, cities, attractions, images and reviews are not in M3. Attractions and maps come with M4; images need a licensed source first.
- Population was dropped: Wikidata mixes city, metro and district figures, so it would mislead.
- The editorial text (summaries, best months, budget tier) was written for Atlas and is marked `[CONFIRM: editorial review]` in the seed file’s notice. It must be reviewed by a person before launch. Coordinates and country facts come from Wikidata (CC0) and are attributed on every place page.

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
