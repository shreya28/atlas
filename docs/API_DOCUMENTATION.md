# API Documentation

The live, authoritative contract is the generated OpenAPI document (`/openapi/v1.json`, browsable through Scalar at `/scalar` in Development). This file records conventions and a per-milestone endpoint index.

Conventions: see [CONVENTIONS.md § API](CONVENTIONS.md#api).

Authentication: cookie session (`.Atlas.Session`, HttpOnly, Secure, SameSite=Lax) plus an antiforgery header `X-XSRF-TOKEN` on state-changing requests.

## Endpoint index

| Milestone | Endpoints |
|---|---|
| M1 | `GET /health/live`, `GET /health/ready`, `GET /api/v1/meta` |
| M2+ | *added as implemented* |
