# ADR-0008: ASP.NET Core Identity with HttpOnly cookie sessions
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Decision
The SPA is served same-origin with the API. Auth uses an HttpOnly, Secure, SameSite=Lax cookie (sliding 14 days), security-stamp revalidation, and antiforgery tokens on state-changing requests. No JWTs are held by browser JavaScript.

## On refresh-token rotation
The brief lists it. With server-validated cookie sessions it is unnecessary for the web client. Session revocation is handled by the security stamp. If a native or mobile client is built, a token endpoint with rotating refresh tokens (reuse detection, hashed storage) is added then.

## Consequences
+ Immune to token theft via XSS-readable storage; simpler client.
- Cross-origin clients need extra work later.
