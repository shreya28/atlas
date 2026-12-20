# Changelog

All notable changes are listed here. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

### Added
- M1 backend: .NET 10 modular-monolith skeleton (`Atlas.Api`, `Atlas.SharedKernel`, `Atlas.Infrastructure`, `Atlas.ServiceDefaults`, `Atlas.MigrationService`, `Atlas.AppHost`). Result type, in-house request dispatcher with a validation pipeline, auditing interceptor, platform schema (outbox, audit log, idempotency keys), health checks, ProblemDetails errors, URL-segment API versioning with per-version OpenAPI, rate limiting, security headers, Serilog and OpenTelemetry. `GET /api/v1/meta`.
- M1 frontend: React 19 / Vite 8 / Tailwind 4 app shell with the grouped sidebar, global search (Ctrl K or /), notifications, profile and theme menus, a mobile drawer and tab bar, the landing page, Settings (appearance and live service status), and honest "not open yet" pages for modules that have not shipped. Light and dark themes, both designed. Respects reduced motion.
- M1 tests: 17 backend (unit, architecture, Testcontainers integration), 8 Vitest, 152 Playwright checks across four viewports, including axe accessibility in both themes.
- CI: GitHub Actions workflow for backend build and tests, an EF model-drift check, and the frontend lint, typecheck, unit, build and e2e steps.
- Local infrastructure: `infrastructure/docker/compose.yaml` (PostGIS 18, Redis 8, Azurite, Mailpit).
- M0: architecture, system design, AI architecture, database design, roadmap, environment and dependency assessment, conventions, testing strategy, 10 ADRs, `.env.example`.
