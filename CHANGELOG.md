# Changelog

All notable changes are listed here. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added
- M14 speed: load tests with the invented data of 10,000 people, and settings that follow from them. The map on a destination's page loads when you scroll to it.
- M14 security: a review against OWASP ASVS 5.0 Level 1. Signing out ends the session on the server too, 10,000 common passwords are refused, and codes in emails stay out of server logs.
- M14 checks: every browser test at four screen sizes and Lighthouse against the production setup; known vulnerabilities also every Monday.
- M14 licences: the website comes with the licence texts of the software and fonts in it.
- M13 production setup: Atlas on one Linux server with Docker, HTTPS, monitoring, and encrypted backups that are tried out by restoring them. Emails wait in the database and are tried again.
- M12 statistics: countries, distances and days travelled, a page for each year, and achievements.
- AI-M9 for admins: what every AI request used, how the services are doing, and an evaluation with fixed questions.
- AI-M8 trip assistant: ask about your trip and get suggestions that you accept or refuse. It takes a limited number of steps and changes nothing by itself.
- M11 travel outlook: weather, official travel advice, distances and exchange rates, each with its source and age.
- M10 community: posts, guides, collections, comments, following, blocking and reporting, with moderators.
- AI-M7 search your memories: describe a moment in your own words and find the journal entry, photo or video. It reads journal texts, captions and places, only your own, with a model on Atlas's own computers.
- AI-M7 places that may fit: when no destination has the words you typed, the page suggests up to six whose descriptions come closest.
- AI-M7 search index: words and meaning combined in PostgreSQL with pgvector. What is deleted leaves the index at once, and the model can be replaced without a gap.
- AI-M7 tests: isolation between people, deletion while the index is being written, a change of model, and 32 questions with known answers against the real model.
- M9 travel journal: write entries with a date, a place and photos. A journal is private, or shared for reading with the people on its trip.
- M9 memories: photos and videos on a timeline by month and trip, with captions, places, albums and a viewer that works from the keyboard. 1 GB each.
- M9 privacy: photos are saved again without their hidden details, and the place is kept only on request and shown only to you. Location and device details are wiped from videos.
- M9 tests: handmade photos and videos that carry a location, permission tests for every route, and browser journeys with a real video in both themes on four viewports.
- M8 expenses: add what a trip costs in any currency, split it equally, by exact amounts, percentages or shares, and see who owes whom with the fewest payments. Record payments made outside Atlas; it moves no money.
- M8 budgets: a budget for the trip and limits by category, with a notification at 80% and 100%. Spending by category and by day, an overview of all trips, a spreadsheet download and a report to print or save as PDF.
- M8 currencies: the European Central Bank's daily reference rates, fetched in the background without a key, or the rate you type. An expense keeps its rate.
- M8 tests: property-based tests that shares and balances always add up exactly, API tests on real PostgreSQL, and browser journeys with axe in both themes on four viewports.
- M7 group travel: invite people to a trip by email, let them edit or only view, suggest and chat, and change or end that at any time. Vote on ideas and put them on a day.
- M7 live updates: everyone with a trip open sees changes, votes and messages without reloading, and who else is there. The bell shows invitations and news.
- M7 shared documents: files stay private to the person who added them, even from the trip's owner, until they share them with the trip.
- M7 tests: a two-browser journey over a real WebSocket, role and access rules for every route group, live-message isolation, simultaneous edits, and axe in both themes.
- AI-M5 Grok adapter, switched off. It costs money, so it can only run with a key, a monthly budget and a deliberate change to three more settings. Each call sets its worst-case cost aside in the database first and is refused when that no longer fits.
- M6 AI trip planner: choose a place, dates, budget, pace and interests and get a day-by-day plan with estimated costs. Ask for changes in a chat or edit by hand; the page shows exactly what changed, with undo. Save the plan to My trips.
- M6 works without AI too: a plan from catalogue sights, by choice or when no AI service can answer, and it always says which one you got.
- M6 consent: nothing goes to an AI provider until an adult accepts a notice saying what is sent. It can be withdrawn in Settings. Each person gets 30 AI requests in 24 hours.
- M6 tests: planner rules, 14 API scenarios with a scripted AI, and browser journeys with axe in both themes on four viewports.
- AI-M6 AI resilience: a failing AI provider is skipped for a while instead of slowing every request, rate limits and daily quotas are respected, identical requests share one call, and each request has an overall time limit.
- AI-M4 Ollama adapter: private summaries, report sorting and search embeddings run on a local model (`granite4.1:3b` and `nomic-embed-text:v1.5`), with no key. Ollama's cloud models are refused, so local-only data stays on the machine.
- AI-M4: embedding requests must say whether a text is a document or a search query; providers can have their own timeouts; AI adapters no longer follow redirects.
- AI-M3 OpenRouter adapter: free (`:free`) models only (`nvidia/nemotron-3.5-super-vl:free`, `z-ai/glm-5.3:free`, `google/gemma-4-31b-it:free`). A paid model is refused at start-up and before sending, and every request is capped at a price of zero and skips providers that keep prompts. Rate limits, outages and used-up daily allowances fall through to the next provider.
- AI-M2 Gemini adapter: the gateway can use Google's Gemini models on the free tier: `gemini-3.5-flash-lite` first, then `gemini-3.8-flash`, which is marked Degraded because it was unavailable in live checks. Failures are sorted so that a rate limit or outage moves to the next provider, while a refused key switches Gemini off. Confirmed against the live service on 2026-12-22.
- AI-M2 tests: 34 adapter tests against canned Google responses, and an opt-in live test (`ATLAS_LIVE_AI=1`) that never runs in CI.
- AI-M1 AI gateway foundation: one gateway that every AI feature will use, with a provider-neutral contract, a model capability registry (`ai.model_registry`), routing configuration in `ai.json`, and a privacy policy. Private data stays on local models without consent, paid providers cannot run without an approved budget, and every answer says which provider and model gave it. No AI provider is connected yet: requests report that none is available, and features use their non-AI fallback.
- AI-M1 tests: 60 unit tests with scripted fake providers (routing, fall-through, timeouts, data classes, guards, capabilities, configuration, prompt-injection fencing), architecture rules that keep provider SDKs out of modules, and registry tests on real PostgreSQL.
- M5 My trips: create a trip from a name and dates (or from a place page with "Plan a trip here"), with places on a route, upcoming and past lists, and status, time zone and currency. Changing the dates moves every day's plans with them; shortening a trip that would drop planned days is refused with the dates named.
- M5 day-by-day plans: activities with kind, times, place, estimated cost and booking reference, reordered within a day or moved to another day; day names and notes; an estimated total in the trip's currency. Edits made elsewhere are detected and never silently overwritten.
- M5 stays and journeys (local wall-clock times, booking references only), shown on the days they happen.
- M5 private trip documents: PDF, JPEG, PNG or WebP (checked by content), up to 10 MB each and 200 MB per account, stored in private blob storage and downloaded only through the API.
- M5 packing lists with groups, progress and "untick everything", and email reminders sent once at the time you choose, to a confirmed address.
- M5 tests: backend integration tests for every route including isolation between accounts, cascades and blob clean-up, export and erase; Vitest for the date and formatting helpers; e2e journeys, error and loading states and axe in both themes on four viewports.
- M4 interactive map: every catalogue place on a world map (MapLibre over OpenFreeMap / OpenStreetMap), clustered with counts, with saved and visited layers, filters kept in the address bar, a selected-place panel, "What's near" the map centre, and a text list of the places in view. Designed messages when the map cannot load or the browser has no WebGL.
- M4 sights: 500 notable sights for all 67 places from Wikidata (CC0), shown on each place page closest first with distances and a small map; `GET destinations/{slug}/attractions` and `GET map/near` use PostGIS radius search.
- M4 visited places: mark a place as visited with an optional year; listed on the bucket list and the map, included in "Download my data" and erased with the account.
- M4 routes: draw a collection as a route with straight-line leg distances and a total (`GET me/collections/{id}/route`).
- M4 tests: 147 backend (distances checked against an independent geodesic, radius edges, query plans, isolation), 34 Vitest, map journeys, payload and frame-rate checks, axe on four viewports.

### Changed
- Deleting a trip keeps the journals, albums and photos linked to it, and makes the shared ones private.
- Reading photos and videos has its own request limit, so that a page of thumbnails can't use up everyone's.
- Deleting a trip or an account also deletes the expenses of the trips that go. In other people's trips a deleted account becomes an unnamed "Former member", so that their balances stay right.
- Days, stays and journeys refuse an edit based on an old version, as trips and activities already did.
- "Download my data" lists trips under `savedInOtherAreas.trips.trips`, next to your ideas, messages and invitations.
- The privacy notice covers shared trips, plans and AI; its version is now 2026-12-23.
- YamlDotNet (used by the local orchestration host) is pinned to 18.1.2 for GHSA-r5w3-c3gf-w53h.
- The privacy notice covers trips, private trip documents and reminder emails; its version is now 2026-12-22, so new sign-ups record consent to this text.
- Validation errors on nested request bodies are keyed by the field's own name (`title`, not `body.title`).
- The privacy notice describes saved, collected and visited places and map tiles; its version is now 2026-12-21.
- Short distances read in metres ("450 m") and one decimal under 10 km.

### Fixed
- AI gateway: when the overall time limit ran out, one more provider could still be asked.
- New sign-ups recorded the 2026-12-20 privacy-notice version instead of 2026-12-22, because a stale setting overrode the new version.
- Picking a filter straight after clearing the search box could restore the old search (Destinations).

### Added
- M3 destinations: a curated catalogue of 67 places in 37 countries (20 in India), seeded on every migration run without overwriting or deleting. Coordinates and country facts from Wikidata (CC0, attributed); summaries, best months and budget tiers by Atlas editors, pending editorial review.
- M3 search: full-text plus typo-tolerant (trigram) search across names, countries and what a place is good for; filters by continent, country, budget, month and trip style; sort by best match, name or budget; keyset paging.
- M3 pages: Discover (in season now, picks for your travel styles, next month, by continent), Destinations search with filters kept in the address bar, and a page per place with its season, budget, styles, currency, nearest places and sources.
- M3 bucket list: save places, group them into private collections (create, rename, delete, add, remove). Included in "Download my data" and erased with the account.
- M3 tests: 122 backend (search, paging, query plans, cross-account isolation), 29 Vitest, new Playwright journeys and axe checks on four viewports.

### Changed
- Queries no longer retry client errors (404, 401, 400), so "not found" shows at once.
- CI also checks the Destinations model for drift.

### Fixed
- Compose Postgres no longer restarts itself under load (runs with an init process; see IMPLEMENTATION_STATUS, M2).
- Unhandled server exceptions are now always logged with a trace id; client disconnects are recorded as 499.

### Added
- M2 accounts: sign up with email confirmation (Mailpit locally), sign in and out, "keep me signed in", forgot and reset password, change password, sign out everywhere, lockout after 5 failed attempts, and per-IP rate limits on auth endpoints. Cookie sessions (HttpOnly, SameSite=Lax, `__Host-` and Secure outside development) with antiforgery tokens; no tokens in browser storage. Responses never reveal whether an email address has an account.
- M2 profiles: name, profile address (handle), bio, home city, private or public visibility, and a profile photo (checked by content, cropped to 512 px WebP, location and camera details removed, stored privately and served only through the API). Public profile pages at `/u/{handle}`; private and unknown profiles both show "not found".
- M2 preferences: currency, kilometres or miles, and travel styles.
- M2 data rights (DPDP Act): consent recorded at sign-up, download of all account data as JSON, and account deletion confirmed with the password. Draft privacy notice and terms page, marked for legal review.
- M2 web: sign-in, sign-up, check-email, verify-email, forgot and reset password pages; profile page; account sections in Settings; account menu in the header; "Your world", "Plan" and "Personal" pages now ask guests to sign in and return them afterwards.
- M2 tests: 71 backend (including cross-account isolation and real email flows), 18 Vitest, account journeys in Playwright on four viewports, axe checks on every new page in both themes.
- M1 backend: .NET 10 modular-monolith skeleton (`Atlas.Api`, `Atlas.SharedKernel`, `Atlas.Infrastructure`, `Atlas.ServiceDefaults`, `Atlas.MigrationService`, `Atlas.AppHost`). Result type, in-house request dispatcher with a validation pipeline, auditing interceptor, platform schema (outbox, audit log, idempotency keys), health checks, ProblemDetails errors, URL-segment API versioning with per-version OpenAPI, rate limiting, security headers, Serilog and OpenTelemetry. `GET /api/v1/meta`.
- M1 frontend: React 19 / Vite 8 / Tailwind 4 app shell with the grouped sidebar, global search (Ctrl K or /), notifications, profile and theme menus, a mobile drawer and tab bar, the landing page, Settings (appearance and live service status), and honest "not open yet" pages for modules that have not shipped. Light and dark themes, both designed. Respects reduced motion.
- M1 tests: 17 backend (unit, architecture, Testcontainers integration), 8 Vitest, 152 Playwright checks across four viewports, including axe accessibility in both themes.
- CI: GitHub Actions workflow for backend build and tests, an EF model-drift check, and the frontend lint, typecheck, unit, build and e2e steps.
- Local infrastructure: `infrastructure/docker/compose.yaml` (PostGIS 18, Redis 8, Azurite, Mailpit).
- M0: architecture, system design, AI architecture, database design, roadmap, environment and dependency assessment, conventions, testing strategy, 10 ADRs, `.env.example`.
