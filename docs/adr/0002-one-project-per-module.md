# ADR-0002: One project per module, internal by default
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Decision
Each module is a single .csproj with Domain/Application/Infrastructure/Endpoints/Contracts folders. Everything except Contracts and the module entry point is internal.

## Alternatives
Four projects per module (≈40 projects): stronger physical separation, but heavy navigation and build overhead for no extra safety, since internal visibility plus architecture tests give the same guarantees.

## Consequences
Layer rules inside a module (Domain must not use EF Core) are enforced by architecture tests rather than project references.
