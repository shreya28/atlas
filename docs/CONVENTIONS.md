# Conventions

## C# / .NET
- File-scoped namespaces, nullable enabled, `TreatWarningsAsErrors` in `src/`, analyzers at `latest-recommended`.
- Types `internal` by default; only `Contracts/` and the module entry point are public.
- One command or query per file, next to its handler and validator: `Features/CreateTrip/{CreateTripCommand, Handler, Validator, Endpoint}.cs` (vertical slices inside Application).
- Handlers return `Result<T>`. Exceptions are for truly exceptional states only.
- No `DateTime.Now`; use `IClock.UtcNow`. No `double`/`float` for money; use `decimal` / `Money`.
- `async` all the way, with `CancellationToken` passed through every I/O call.
- Logging: structured message templates (`"Trip {TripId} created"`), no string interpolation, no PII.

## API
- `/api/v1/<module>/<resource>`, plural nouns, kebab-case.
- `GET` is safe and idempotent; `POST` creates (201 + `Location`); `PATCH` partial update; `PUT` full replace; `DELETE` → 204.
- Errors: ProblemDetails + `errorCode` (`trips.not_found`, `auth.email_not_verified`).
- Not found **and** not authorised for private resources → 404.
- Lists return `{ items, nextCursor }`.

## TypeScript / React
- Strict TS, no `any` (lint error), function components, feature folders.
- Server data only through TanStack Query hooks in `features/<x>/api.ts`.
- Styling only through Tailwind token classes; raw hex values in components are a lint error.
- Every interactive element is keyboard-reachable with a visible focus ring; icons have labels.

## Git
- `main` is always green. Work happens on `feat/<milestone>-<topic>`, merged after the checkpoint passes.
- Conventional commits: `feat(trips): …`, `fix(expenses): …`, `test(…)`, `docs(…)`, `chore(…)`.
- Never commit `.env`, secrets, `bin/`, `obj/`, `node_modules/` or `dist/`.

## Secrets
- Local: `dotnet user-secrets` for the API and `.env` for compose (copied from `.env.example`). Production: `infrastructure/production/.env` and `secrets/`, made on the server by `./atlas setup` and ignored by git.
- The frontend never holds a provider key. Map tiles use keyless OpenFreeMap. If a keyed tile provider is ever used, the key is domain-restricted.
