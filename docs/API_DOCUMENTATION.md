# API Documentation

The live, authoritative contract is the generated OpenAPI document (`/openapi/v1.json`, browsable through Scalar at `/scalar` in Development). This file records conventions and a per-milestone endpoint index.

Conventions: see [CONVENTIONS.md § API](CONVENTIONS.md#api).

Authentication: cookie session (`.Atlas.Session`, HttpOnly, Secure, SameSite=Lax) plus an antiforgery header `X-XSRF-TOKEN` on state-changing requests.

## Endpoint index

| Milestone | Endpoints |
|---|---|
| M1 | `GET /health/live`, `GET /health/ready`, `GET /api/v1/meta` |
| M2+ | *added as implemented* |

## M1 endpoints

| Method and path | Auth | Rate limited | Response |
|---|---|---|---|
| `GET /health/live` | none | no | `200` while the process is running |
| `GET /health/ready` | none | no | `200` when the database is reachable, otherwise `503` |
| `GET /api/v1/meta` | none | yes (600 per IP per minute; `429` problem+json with `Retry-After` and `errorCode: rate_limited`) | `{ name, version, environment, serverTimeUtc, database: "connected" \| "unavailable" }` |

OpenAPI: `/openapi/v1.json`, with the Scalar UI at `/scalar`. Both exist only in Development and Testing, never in Staging or Production.

Every `/api` response carries `Cache-Control: no-store`, `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY` and a deny-all `Content-Security-Policy`. Errors are RFC 9457 ProblemDetails with a `traceId`.
