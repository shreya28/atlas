# Testing Strategy

| Layer | Tooling | Scope | Runs |
|---|---|---|---|
| Unit | xUnit v3 + AwesomeAssertions | Domain invariants (money, splits, itinerary rules), handlers with in-memory fakes, AI router/policy logic | every build |
| Property-based | FsCheck (xUnit integration) | Settlement balancing, rounding, date-range logic | every build |
| Architecture | ArchUnitNET or NetArchTest | Module boundaries, layer rules, no entities in endpoints | every build |
| Integration | `WebApplicationFactory` + Testcontainers (our PostGIS + pgvector image, Azurite, Mailpit) | Real HTTP + real DB: auth flows, isolation, migrations, spatial queries, concurrency | every PR (needs Docker) |
| AI contract | Recorded provider responses (HTTP fixtures) + fault injection | Error taxonomy, fallback, circuit breaker, schema validation | every PR |
| AI live smoke / eval | Real providers when keys exist | Scenario scoring, quota behaviour | nightly / manual; never blocks a PR on provider outages |
| Frontend unit | Vitest + Testing Library | Hooks, forms, Zod schemas, components | every PR |
| E2E | Playwright (Chromium + WebKit, 4 viewports) | Critical journeys, console-error guard, multi-user real-time | every PR (smoke) + nightly (full) |
| Accessibility | axe-core in Playwright, Lighthouse | WCAG 2.2 AA | per milestone |
| Load | k6 (`tests/load/run.sh`, workflow "Load test") | P50/P95/P99 and requests per second against the whole production setup with 10,000 people's invented data | Before a release, and when the test or the database settings change |
| Every page, four screen sizes | Playwright and Lighthouse (`tests/browser/run.sh`, workflow "All pages in a browser") | All browser tests on desktop, laptop, tablet and phone against the production setup; speed, accessibility and good practice of six pages | Before a release |

Non-negotiables:

1. **Isolation tests** for every user-owned resource type (user B cannot read, list, update or delete user A's data).
2. If Docker is unavailable, integration tests are **skipped with an explicit reason**. They never report as passed.
3. A milestone report quotes the actual test-run summary (counts, failures). Results are never paraphrased from memory.
4. A bug fix comes with a regression test that fails before the fix.
