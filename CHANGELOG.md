# Changelog

All notable changes are listed here. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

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
