# ADR-0003: One database, a schema and DbContext per module, plus an outbox
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Decision
PostgreSQL 18 with PostGIS (pgvector from AI-M7). Each module owns a schema, a DbContext and its migrations. Cross-module writes go through a transactional outbox processed by a background worker (SKIP LOCKED).

## Consequences
+ Clear data ownership; a module could move to its own database later.
- No cross-schema joins in module code. Read models or query contracts are used instead.
- Cross-module consistency is eventual (seconds).
