# ADR-0008: ASP.NET Core Identity with HttpOnly cookie sessions
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Decision
The SPA is served same-origin with the API. Auth uses an HttpOnly, Secure, SameSite=Lax cookie (sliding 14 days), security-stamp revalidation, and antiforgery tokens on state-changing requests. No JWTs are held by browser JavaScript.

## On refresh-token rotation
The brief lists it. With server-validated cookie sessions it is unnecessary for the web client. Session revocation is handled by the security stamp. If a native or mobile client is built, a token endpoint with rotating refresh tokens (reuse detection, hashed storage) is added then.

## Consequences
+ Immune to token theft via XSS-readable storage; simpler client.
- Cross-origin clients need extra work later.

## As implemented (M2, 2026-12-20)

- Cookie `atlas_session` in Development/Testing; `__Host-atlas_session` (Secure, Path=/) everywhere else. Sliding 14 days when "keep me signed in" is ticked, otherwise a browser-session cookie.
- The security stamp is rechecked every `Auth:SessionRevalidationInterval` (default 1 minute), so a password change or "sign out everywhere" ends other sessions within a minute.
- Antiforgery: `GET /api/v1/auth/csrf` returns a token for the `X-XSRF-TOKEN` header, paired with a SameSite=Strict cookie. Middleware validates every POST/PUT/PATCH/DELETE under `/api`. The token is tied to the signed-in identity, so the web client keeps it only in memory and fetches a new one after sign-in, sign-out and account deletion, retrying once on `auth.antiforgery`.
- Data Protection keys are stored in `platform.data_protection_keys`, so cookies survive restarts and work across instances.
