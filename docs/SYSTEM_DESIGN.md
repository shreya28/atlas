# ATLAS System Design

## 1. Deployment topology

| Environment | Composition |
|---|---|
| Local dev | Aspire AppHost starts: Postgres 18 + PostGIS + pgvector (one pinned image), Azurite, Mailpit, Atlas.Api, Vite dev server. Ollama is optional (`ai` profile). Plain `docker compose` is also supported for people without Aspire |
| CI | GitHub Actions: build + unit tests + architecture tests; integration tests on Testcontainers; frontend lint, typecheck, build and Playwright against a composed stack |
| Production (M13) | One Linux server with Docker, on any host ([ADR-0011](adr/0011-one-server.md)): Caddy (HTTPS, the SPA as static files, proxy to the API) · Atlas.Api · PostgreSQL · uploaded files in a folder · a nightly encrypted backup · Prometheus, Alertmanager and node-exporter. How to run it: [infrastructure/production](../infrastructure/production/README.md) |

Same-origin serving is deliberate: cookie auth then works with `SameSite=Lax/Strict` and no third-party cookie issues.

## 2. Request pipeline (API)

```
Kestrel → ForwardedHeaders → ExceptionHandler (ProblemDetails) → HSTS/HTTPS → SecurityHeaders (CSP etc.)
 → CORS (dev only; prod is same-origin) → RateLimiter → Authentication (cookie) → Authorization (policies)
 → Antiforgery (state-changing requests) → OutputCache (public GETs) → Endpoint
 → Dispatcher pipeline: Logging → Validation (FluentValidation) → Resource authorization → Transaction/UoW → Handler
```

- **API versioning:** URL segment `/api/v1/...` (Asp.Versioning). OpenAPI document per version.
- **Errors:** RFC 9457 ProblemDetails with `traceId` and stable `errorCode` strings. Validation errors list per-field messages. Stack traces and internal details never reach the client.
- **Pagination:** keyset (cursor) pagination for feeds and large lists (`?cursor=…&limit=…`), offset pagination only for small admin tables. The response envelope is `{ items, nextCursor }`.
- **Idempotency:** `Idempotency-Key` header (a UUID) on adding an expense or a payment, and on uploading a photo or video. As built in M8 the key is stored on the row itself with a unique index per trip and person, so it works for as long as the row exists and needs no clean-up. A repeat answers with the first result.

## 3. Authentication & authorization

- **ASP.NET Core Identity** (password hashing PBKDF2 with Identity v3 defaults, lockout, email confirmation, password reset tokens), stored in the `identity` schema.
- **Session:** an HttpOnly, Secure, `SameSite=Lax` cookie with a 14-day sliding expiration. Each session has a random id; signing out records it as ended, so a copy of the cookie stops working too. The security stamp is checked again every minute, so logout-everywhere and a password change end the other sessions. **No tokens in localStorage or sessionStorage.** Antiforgery tokens protect state-changing requests (ADR-0008).
- **Roles:** `User`, `Moderator`, `Admin`. **Policies** cover feature-level access (e.g. `AdminOnly` for the AI observability dashboard).
- **Resource authorization (the critical part):** every query on owned data is filtered by the owner or membership *in the query itself* (never fetch-then-check alone). Trip access goes through `TripMembership(role: Owner | Editor | Viewer)`. Integration tests in every milestone include an **isolation test**: user B gets `404` (not `403`, so existence is not revealed) for user A's private resources.
- **Rate limiting:** a fixed window per IP on auth endpoints (login, register, reset), a token bucket per user on AI endpoints (also bound by the AI quota manager), and a global concurrency limiter.
- **Optional later:** external login (Google) and passkeys, as an M2 stretch item if time allows; not promised.

## 4. Real-time (SignalR)

As built in M7:

- One hub, `/hubs/live`, one connection per open tab. The session cookie is required and other origins are refused, because CORS does not cover WebSockets.
- **No SignalR groups.** Each message goes to the user ids that are members at that moment, so removing someone takes effect at once.
- The server sends `tripChanged { tripId, area }`; clients invalidate that part in TanStack Query and read it through the API. No content travels over the hub.
- One endpoint filter on the whole trips route group sends it after every successful write, so a new route cannot forget to.
- After a reconnect, clients refresh everything they show.
- **Concurrency:** Postgres `xmin` on trips, days, activities, stays, journeys and ideas. A stale edit gets `409 trips.changed`; nothing is merged automatically.
- Scale-out: a shared backplane and shared presence are needed before more than one API process runs. One process is the design for now (ADR-0011).

## 5. Files & media

As built in M5 (documents) and M9 (memories):

- **Upload:** the browser sends the file to the API, which checks who is asking, the size, the quota and the content, and only then stores it. The design had short-lived SAS links straight to storage. Going through the API keeps one access check and one origin, and nothing unchecked is ever stored.
- **Photos** (JPEG, PNG, WebP, up to 25 MB): the type is read from the content, the pixel count is checked before decoding, and at most two are processed at a time. The date, and the place if the person asks for it, are read first. The photo is then drawn again as WebP at up to 2560 and 480 pixels, so no hidden details survive. The original is not kept.
- **Videos** (MP4, MOV, up to 100 MB): not re-encoded. The place, device details and every track that is not picture or sound are overwritten in the file. A file that can't be read this way is refused.
- **HEIC** is refused on the server. The file picker accepts only JPEG, PNG and WebP, for which iPhones normally convert.
- **Reading:** always through the API, which checks access on every request, answers byte ranges so that videos can be skipped through, and lets the browser reuse its copy only after asking (`private, no-cache` with an ETag).
- **Community photos** (M10) are copies of the saved memory, not links to it. They carry no place or date, and are read only through the API, which checks the post's audience each time.
- **Containers:** `avatars`, `trip-documents`, `memories` and `community`, all private.

## 6. Caching

| What | Where | TTL / invalidation |
|---|---|---|
| Public destination pages, catalogues | Not cached: M14 measured about 3 ms for them, so a cache isn't needed | – |
| External API results | PostgreSQL, so that the last good answer survives an outage | Weather is fresh for 3 hours and usable, marked as old, for 48. Exchange rates are kept for good; the list of travel advice is read once a day |
| AI responses for identical deterministic requests | Not built (no Redis, ADR-0011) | 24 h, keyed by a hash of (task, model, normalised input) |
| Per-user data | not cached server-side | TanStack Query handles client caching |

## 7. Background processing

`IHostedService` workers with Postgres-backed job tables (outbox dispatcher, media processing, email sending, reminders, AI provider health probes). Jobs use `SELECT … FOR UPDATE SKIP LOCKED`, so they work safely with more than one replica. No separate queue infrastructure until load proves it necessary (Rule 7).

## 8. Visual design system (summary; built in M1)

**Identity:** editorial travel magazine meets a calm, precise product UI. Original, not imitative.

| Token | Light | Dark (designed, not inverted) |
|---|---|---|
| `--bg` | Ivory `#FAF6EF` | Deep pine-charcoal `#141815` |
| `--surface` | Sand `#F1EADF` | `#1C211D` |
| `--surface-raised` | `#FFFDF9` | `#232923` |
| `--text` | Charcoal `#1F2421` | Warm ivory `#ECE6DA` |
| `--text-muted` | Taupe `#6E655B` | `#A89F92` |
| `--accent` | Forest `#1F4D3A` | Sage-forest `#7FAE92` (lifted for contrast) |
| `--accent-2` | Terracotta `#B5603F` | `#D08460` |
| `--olive / --sage` | `#6B6B3A` / `#A7B8A0` | `#9A9A62` / `#7E9278` |
| `--border` | `#E4DACB` | `#2E352F` |

The exact values are tuned at M1 against WCAG AA (body text ≥ 4.5:1) with an automated contrast check.

- **Type:** a display serif for editorial headings (candidates: *Fraunces* or *Newsreader*, both OFL; final pick at M1 after specimen comparison), *Inter* or *Geist* for UI. Fonts are self-hosted, so there are no third-party font requests.
- **Shape:** 6–10 px radii, 1 px hairline borders, two elevation levels only, no glassmorphism, no decorative gradients except photographic scrims.
- **Motion:** 150–250 ms ease-out for UI, 400–600 ms for editorial reveals. Everything respects `prefers-reduced-motion`.
- **States:** every data view ships with skeleton, empty, error and success states. Destructive actions always go through a confirmation dialog.

## 9. Observability

- OpenTelemetry traces, metrics and logs through Aspire ServiceDefaults. The Aspire dashboard in dev, in production Prometheus takes the metrics, Alertmanager emails the operator, and logs stay in Docker.
- Serilog structured logs with a redaction enricher (emails, tokens, prompt bodies and document text never logged; user IDs hashed in AI logs).
- Health checks: `/health/live` (process) and `/health/ready` (Postgres, uploaded files, waiting emails; AI providers reported as *degraded*, never *unhealthy*, because AI has fallbacks). Each is also the metric `atlas.health.status`. In production the web server does not forward `/health`.
- Custom metrics: request latency P50/P95/P99 per endpoint, cache hit ratio, AI calls by provider/model/outcome, fallback count, quota remaining.

## 10. Privacy

- Data minimisation: only the fields a feature needs. Location history is opt-in.
- Users can export all their data (JSON, with an address for each photo and video) and delete their account (hard-deleted after a 30-day grace period), from M2/M10.
- Public, followers and private visibility on journals, posts and profiles. Public feeds query only `visibility = Public` rows *and* never join private trip data.
- AI consent: see AI_ARCHITECTURE §6.
