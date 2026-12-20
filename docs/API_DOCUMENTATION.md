# API Documentation

The live, authoritative contract is the generated OpenAPI document (`/openapi/v1.json`, browsable through Scalar at `/scalar` in Development). This file records conventions and a per-milestone endpoint index.

Conventions: see [CONVENTIONS.md § API](CONVENTIONS.md#api).

Authentication: cookie session (`.Atlas.Session`, HttpOnly, Secure, SameSite=Lax) plus an antiforgery header `X-XSRF-TOKEN` on state-changing requests.

## Endpoint index

| Milestone | Endpoints |
|---|---|
| M1 | `GET /health/live`, `GET /health/ready`, `GET /api/v1/meta` |
| M2 | `auth/*`, `me/*`, `profiles/{handle}` (below) |
| M3+ | *added as implemented* |

## M1 endpoints

| Method and path | Auth | Rate limited | Response |
|---|---|---|---|
| `GET /health/live` | none | no | `200` while the process is running |
| `GET /health/ready` | none | no | `200` when the database is reachable, otherwise `503` |
| `GET /api/v1/meta` | none | yes (600 per IP per minute; `429` problem+json with `Retry-After` and `errorCode: rate_limited`) | `{ name, version, environment, serverTimeUtc, database: "connected" \| "unavailable" }` |

OpenAPI: `/openapi/v1.json`, with the Scalar UI at `/scalar`. Both exist only in Development and Testing, never in Staging or Production.

Every `/api` response carries `Cache-Control: no-store`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY` and a deny-all `Content-Security-Policy`. Errors are RFC 9457 ProblemDetails with a `traceId`.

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
