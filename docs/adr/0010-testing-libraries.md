# ADR-0010: Testing libraries
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Context
FluentAssertions v8 is under a commercial licence.

## Decision
xUnit v3 (4.0.x), AwesomeAssertions (Apache-2.0 community fork with the same fluent API), FsCheck for property tests, Testcontainers 4.17, Playwright 1.66, Vitest, k6 for load.

## Consequences
No licence cost; switching back to FluentAssertions later is a namespace change if desired.
