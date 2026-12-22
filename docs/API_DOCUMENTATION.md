# API Documentation

The live, authoritative contract is the generated OpenAPI document (`/openapi/v1.json`, browsable through Scalar at `/scalar` in Development). This file records conventions and a per-milestone endpoint index.

Conventions: see [CONVENTIONS.md § API](CONVENTIONS.md#api).

Authentication: cookie session (`.Atlas.Session`, HttpOnly, Secure, SameSite=Lax) plus an antiforgery header `X-XSRF-TOKEN` on state-changing requests.

## Endpoint index

| Milestone | Endpoints |
|---|---|
| M1 | `GET /health/live`, `GET /health/ready`, `GET /api/v1/meta` |
| M2 | `auth/*`, `me/*`, `profiles/{handle}` (below) |
| M3 | `destinations*`, `me/saved-places*`, `me/collections*` (below) |
| M4 | `destinations/{slug}/attractions`, `map/*`, `me/visited-places*`, `me/collections/{id}/route` (below) |
| M5+ | *added as implemented* |

## M1 endpoints

| Method and path | Auth | Rate limited | Response |
|---|---|---|---|
| `GET /health/live` | none | no | `200` while the process is running |
| `GET /health/ready` | none | no | `200` when the database is reachable, otherwise `503` |
| `GET /api/v1/meta` | none | yes (600 per IP per minute; `429` problem+json with `Retry-After` and `errorCode: rate_limited`) | `{ name, version, environment, serverTimeUtc, database: "connected" \| "unavailable" }` |

OpenAPI: `/openapi/v1.json`, with the Scalar UI at `/scalar`. Both exist only in Development and Testing, never in Staging or Production.

Every `/api` response carries `Cache-Control: no-store`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY` and a deny-all `Content-Security-Policy`. Errors are RFC 9457 ProblemDetails with a `traceId`.

## M3 endpoints

All under `/api/v1`. State-changing calls need `X-XSRF-TOKEN` as in M2. `Card` is `{ slug, name, kind, countryCode, countryName, continent, summary, budgetLevel 1–4, bestMonths[], styles[], latitude, longitude, isSaved }` (`isSaved` is always false for guests).

| Method and path | Auth | Query or body | Response |
|---|---|---|---|
| `GET destinations` | none | `q` (≤100), `budget` 1–4 (at most), `continent`, `country` (ISO 3166-1 alpha-2), `style` (repeat, ≤5, all must match), `month` 1–12, `sort` `relevance`\|`name`\|`budget` (default relevance with `q`, else name), `limit` 1–60 (24), `cursor` | `{ items: Card[], total, nextCursor }`; `400` field errors; `400` on `cursor` if it belongs to another search |
| `GET destinations/filters` | none | – | `{ countries: [{ code, name, continent, places }], continents[], styles[], kinds[], total }` |
| `GET destinations/{slug}` | none | – | `{ place: Card, currency, nearby: [{ place, distanceKm }] (4), inMyCollections: [{ id, name }], sources: [{ covers, source, url, licence }] }`; `404 destinations.not_found` |
| `GET me/saved-places` | session | – | `[{ place: Card, savedAt }]`, newest first |
| `PUT me/saved-places/{slug}` | session | – | `204` (idempotent); `404`; `409 saved.limit` (500) |
| `DELETE me/saved-places/{slug}` | session | – | `204` (idempotent) |
| `GET me/collections` | session | – | `[{ id, name, description, placeCount, previewNames[], updatedAt }]` |
| `POST me/collections` | session | `{ name (1–60), description? (≤280) }` | `201 CollectionDetail`; `409 collections.limit` (50) |
| `GET me/collections/{id}` | session | – | `{ id, name, description, places: Card[], createdAt, updatedAt }` |
| `PUT me/collections/{id}` | session | `{ name, description? }` | `204` |
| `DELETE me/collections/{id}` | session | – | `204`; saved places are not touched |
| `PUT me/collections/{id}/places/{slug}` | session | – | `204` (idempotent); `409 collections.full` (200) |
| `DELETE me/collections/{id}/places/{slug}` | session | – | `204` |

Every `me/collections/{id}*` route answers `404 collections.not_found` for a collection that belongs to someone else, exactly as for one that does not exist.

## M4 endpoints

All under `/api/v1`. Distances are great-circle distances on the WGS 84 spheroid, computed by PostGIS (`geography`), in kilometres. `Sight` is `{ id, name, kind (museum|worship|historic|nature|landmark), description, latitude, longitude, distanceKm (0.01), wikidataUrl }`.

| Method and path | Auth | Query or body | Response |
|---|---|---|---|
| `GET destinations/{slug}/attractions` | none | `radiusKm` 0.1–50 (25) | `{ sights: Sight[] (≤50, closest first), radiusKm, source: { covers, source: "Wikidata", url, licence: "CC0 1.0" } }`; `404 destinations.not_found` |
| `GET map/places` | none | same filters as `GET destinations`: `budget`, `continent`, `country`, `style` (repeat), `month` | `{ places: [{ slug, name, kind, countryCode, budgetLevel, latitude, longitude }], total }`, every match in one compact response (under 16 KB for the whole catalogue; tested) |
| `GET map/near` | none (cards carry `isSaved` when signed in) | `lat` −90–90, `lon` −180–180 (both required), `radiusKm` 1–500 (100) | `{ places: [{ place: Card, distanceKm }] (≤20), sights: Sight[] (≤30), radiusKm }`, closest first |
| `GET me/visited-places` | session | – | `[{ place: Card, year, markedAt }]`: years first (newest first), then undated, newest mark first |
| `PUT me/visited-places/{slug}` | session | `{ year? }` 1900 to the current year, optional | `204` (idempotent; a second call replaces the year); `404`; `409 visited.limit` (2,000) |
| `DELETE me/visited-places/{slug}` | session | – | `204` (idempotent) |
| `GET me/collections/{id}/route` | session | – | `{ id, name, stops: [{ slug, name, latitude, longitude, legKm (0.1; null for the first) }], totalKm }` in collection order; `404 collections.not_found` for someone else's collection |

`GET destinations/{slug}` also returns `visited: { year } | null` (always null for guests).

## M2 endpoints

All under `/api/v1`. Every POST, PUT and DELETE needs the `X-XSRF-TOKEN` header from `GET auth/csrf`; without it the answer is `400` with `errorCode: auth.antiforgery`. Fetch a new token after signing in or out. "Auth limit" means the `auth` policy: 10 requests per IP per minute (`RateLimiting:AuthPermitPerMinute`).

| Method and path | Auth | Limit | Body | Response |
|---|---|---|---|---|
| `GET auth/csrf` | none | global | – | `{ token }` |
| `GET auth/session` | none | global | – | always `200`: `{ authenticated, user: Me \| null }` |
| `POST auth/register` | none | auth | `{ email, password, displayName, acceptTerms }` | `202 { message }`, identical for new and existing addresses; `400` field errors |
| `POST auth/verify-email` | none | auth | `{ userId, token }` | `204`; `400 auth.invalid_link` |
| `POST auth/resend-verification` | none | auth | `{ email }` | `202`, always |
| `POST auth/sign-in` | none | auth | `{ email, password, rememberMe }` | `200 Me`; `401 auth.invalid_credentials`; `403 auth.locked_out` or `auth.email_not_verified` (only after the right password) |
| `POST auth/sign-out` | none | global | – | `204` |
| `POST auth/sign-out-everywhere` | session | global | – | `204`; all sessions end |
| `POST auth/forgot-password` | none | auth | `{ email }` | `202`, always |
| `POST auth/reset-password` | none | auth | `{ userId, token, newPassword }` | `204`; `400 auth.invalid_link` |
| `POST auth/change-password` | session | auth | `{ currentPassword, newPassword }` | `204`; other sessions end |
| `GET me` | session | global | – | `Me` |
| `PUT me/profile` | session | global | `{ displayName, handle?, bio?, homeCity?, visibility }` | `200 Me`; `409 profile.handle_taken` |
| `PUT me/preferences` | session | global | `{ currency?, distanceUnit: "km"\|"mi", travelStyles[] }` | `200 Me` |
| `PUT me/avatar` | session | global | multipart field `file`, JPEG/PNG/WebP ≤ 5 MB | `200 Me`; `400 avatar.invalid` |
| `DELETE me/avatar` | session | global | – | `200 Me` |
| `GET me/avatar` | session | global | – | `image/webp`; `404` if none |
| `GET me/export` | session | global | – | `atlas-my-data.json` download |
| `POST me/delete` | session | auth | `{ password }` | `204`; account and data removed |
| `GET profiles/{handle}` | none | global | – | public profile, or `404 profile.not_found` (private and unknown look the same) |
| `GET profiles/{handle}/avatar` | none | global | – | `image/webp` for public profiles, otherwise `404` |

`Me` = `{ id, email, memberSince, profile: { displayName, handle, bio, homeCity, visibility, avatarUrl }, preferences: { currency, distanceUnit, travelStyles }, roles }`. Unauthenticated calls to session endpoints answer `401 auth.required` as problem+json, never a redirect.
