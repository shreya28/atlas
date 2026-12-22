# Implementation Status

_Last updated: 2026-12-22_

| Milestone | Status | Evidence |
|---|---|---|
| M0 Discovery & architecture | ✅ Complete (approved) | Docs and 10 ADRs in `docs/` |
| M1 Foundation & design system | ✅ Complete, with one open item (below) | Test runs listed under "M1 verification log" |
| M2 Auth & profiles | ✅ Complete | Test runs listed under "M2 verification log" |
| M3 Destinations | ✅ Complete | Technical and feature audits under "M3 verification log" |
| M4 Maps & places | ✅ Complete | Technical and feature audits under "M4 verification log" |
| M5 My trips | ⏭ Next | – |
| M6 – M14, AI-M1 – AI-M9 | ⏳ Not started | – |

## M4 verification log (2026-12-21 to 2026-12-22, run on the development machine)

### Technical audit

| Check | Command | Result |
|---|---|---|
| Backend build | `dotnet build Atlas.slnx` (Debug and Release, warnings are errors) | 0 warnings, 0 errors |
| Backend tests | `dotnet test --solution Atlas.slnx` | **147 / 147 passed** (unit, architecture, integration against real PostGIS, Azurite and Mailpit). One earlier run logged an `ERR` line from the M2 profile-handle race test, which forces a unique-key clash on purpose; EF Core logs the caught exception. The final run had none |
| Distances | `MapTests`, `VisitedAndRouteTests` | Every sight distance and route leg is checked against an independent WGS 84 (Vincenty) calculation, itself checked against the published Flinders Peak–Buninyong case (54.972 km); within ±0.02 km (sights) and ±0.06 km (legs). Radius edges tested both ways: the farthest sight is in at d + 0.05 km and out at d − 0.05 km; Tokyo is in/out of a Kyoto search at ⌈d⌉ + 1 / ⌊d⌋ − 1 |
| Query plans | `EXPLAIN` with `enable_seqscan=off` | `ST_DWithin` uses the GiST index `ix_attractions_location` |
| EF model drift | `has-pending-model-changes` for Platform, Identity, Destinations | No pending changes |
| Clean-database migrations | `Atlas.MigrationService` against a new empty database | Migrates; 67 places and 500 sights (all 67 places covered); reseeding changes nothing (tested). EF's "failed" probe of the missing history table on first run is expected |
| Frontend lint / types / unit / build | `npm run lint`, `tsc -b`, `vitest run`, `npm run build` | Clean, no build warnings; **34 / 34** Vitest; `npm audit --omit=dev`: 0 vulnerabilities |
| End-to-end (API up) | `npx playwright test --workers=4`, 4 viewports | **270 passed, 6 skipped by design, 0 failed** |
| End-to-end (API down, as in CI) | same, API stopped | **166 passed, 110 skipped with a stated reason, 0 failed** |
| Payload | E2E + integration | `/map/places` for the whole catalogue is under 16 KB. The map engine (993 kB, 263 kB gzipped) and its worker load only on pages with a map; the Destinations page loads neither (tested) |
| Frame rate | E2E, mouse drag across the world map, `requestAnimationFrame` timing | Desktop **60.0 fps** (longest frame 17 ms), laptop **59.5 fps** (longest 33 ms). Headless Chromium with software WebGL on the development machine, one test at a time; not a measurement on real devices. Not measured on tablet or mobile (touch) |
| Real tiles | Headless Chromium against OpenFreeMap, both themes | Style, sprites, fonts and 13–14 vector tiles (~0.5 MB) load; no console errors |
| Accessibility | axe WCAG 2.x A/AA on the map (guest and signed in, with a place selected), a place page with sights and mini map, and the visited dialog; both themes, 4 viewports | No violations (after the fix below) |

Security review:
- New SQL interpolates only fixed fragments and M3's parameterised filter builder; coordinates, radius, ids and limits are Npgsql parameters. Inputs are range-checked (lat −90–90, lon −180–180, radius 1–500 km or 0.1–50 km for sights) and every list is capped (20 places, 30 or 50 sights).
- Visited places and routes are filtered by the session user. Another person's collection answers `404 collections.not_found` on the route endpoint, as on every other collection route (tested). Guests get `401`; `visited` is always null for guests.
- Limits: 2,000 visited places; years 1900 to the current year.
- DPDP: visited places are in "Download my data" and erased with the account (tested). The privacy notice now lists saved, collected and visited places and explains the map tiles (below). Its version moved to 2026-12-21, so new sign-ups record consent to this text.
- Third party at runtime: the browser fetches map tiles from OpenFreeMap. That shows them the visitor's network address and the map area, nothing about the account; saved and visited places are drawn locally. No key, no cost.
- Wikidata is used only by the offline seed tool (`tools/seed/fetch-attractions.mjs`), which sends place coordinates and nothing personal.
- For M13: the SPA needs a CSP allowing `https://tiles.openfreemap.org` (connect-src, img-src) and `worker-src 'self' blob:`, and must serve `.mjs` as JavaScript (recorded in ADR-0007).

### Feature audit

Checked by E2E on desktop 1440, laptop 1280, tablet 820 and mobile (Pixel 7), and by screenshots with real tiles in both themes:

| Page | Loading | Empty | Error | Success |
|---|---|---|---|---|
| Interactive map | skeleton, "Loading the map…", list skeleton | "No places match these filters"; "No places in this part of the map"; layer hidden message; "Nothing within 100 km" | places: alert with Try again (tested); base map fails: designed message, list still works (tested); no WebGL: designed message, list still works (tested) | clustered places with counts, saved and visited layers, filters in the address bar, selected-place panel, "What's near", places in view as an accessible list, collection route with legs and total |
| Place page, sights | map and list skeletons | "We don't list any sights within this distance yet" | error with Try again | sights closest first with distances (m under 1 km), mini map, Wikidata and OpenStreetMap credit |
| Visited (place page) | spinner on save | "I've been here" | error shown in the dialog | year optional, change or remove; button shows "Visited in 2019" |
| Bucket list | skeletons | "No visits recorded yet" | per-section error with Try again | "Places you've been" with years; "See them on the map" |
| Collection | – | route link hidden below two places | – | "Show the route on the map" |

Found and fixed during the audit:
- **The map never drew in a production build.** MapLibre looks for its worker next to its own module, which bundling moves. The worker URL is now set explicitly.
- **The map frame collapsed to zero height**, so the map was blank while reporting "ready". MapLibre's stylesheet outranked Tailwind's layer. Fixed with an inline style; the tests now check the canvas fills its frame.
- **A cleared search could come back** (from M3): picking a filter right after clearing the search box rebuilt the address from the previous render and restored the old query (seen on tablet). The Destinations and map pages now build on the address as it is. Repeated runs pass.
- Cluster circles had no counts; dark-theme map controls were bright white boxes; a "Sign in" link inside a sentence had no underline (axe); sight lines repeated the kind ("Museum, museum in …"). All fixed.
- Two "Wikidata" links on a place page broke an M3 test's locator; the sources list is now labelled.
- The Wikidata import timed out on dense cities. It now fetches candidates and labels in two steps, halves the radius after a timeout and skips (rather than stops) a place it cannot fetch.
- One map filter test failed once under load during the fixes and did not reproduce in 24 further runs; noted, not explained.

### Decisions (made without a checkpoint, per the standing instruction)

- **Base map: OpenFreeMap** (OpenStreetMap data, free, no key), `positron` and `dark` styles, overridable by environment variable. Tests replace the style with a plain local one, so CI never depends on it.
- **Sights from Wikidata (CC0)**: up to 8 per place within 15 km (cities and towns) or 40 km, of five kinds, with articles in at least 4 Wikipedias. 500 sights. Twelve places have fewer than 8 (Rishikesh 2; Gangtok and Leh 3). Some Wikidata classes are odd (Heliopolis is filed as a place of worship); left as published, for the editorial review.
- **Visited places** are a separate private list with an optional year, not a flag on saved places.
- **Routes** are straight great-circle legs between a collection's places, labelled as such ("real journeys are longer"). Road routing comes with trip planning.
- **Accessibility**: every map has a text equivalent beside it; the map is never the only way to reach a place.
- The map engine gets its own chunk and the build warning limit is set just above it (1,100 kB), with the reason in `vite.config.ts`.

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
4. Editorial review of the seed data before launch: M3 place text (`[CONFIRM: editorial review]`) and the M4 sights from Wikidata.
5. Legal review of the privacy notice, which now also covers visited places and map tiles. Decide whether people who signed up under the 2026-12-20 version must be asked to agree again.
