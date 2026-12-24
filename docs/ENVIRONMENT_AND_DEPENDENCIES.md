# Environment, Technology Compatibility & External Dependencies

Checked on **2026-12-20**. Versions came from the live registries (NuGet flat-container API, npm registry, and Microsoft's `dotnet/release-metadata`), not from memory. Before each milestone installs anything, its versions are checked again.

## 1. Development machine assessment

| Item | Found | Status / action |
|---|---|---|
| OS | Windows 11 Home 10.0.26300 | OK |
| CPU / RAM | 18 logical cores / 15.6 GB | OK for the dev stack. **RAM is tight** if Postgres, Redis, Azurite, Mailpit, the API, Vite *and* an Ollama model run together (see risk R3) |
| GPU | Intel Arc (integrated) | Ollama runs on CPU or with limited Arc acceleration, so small models only (≤ 4B params, quantised) |
| Disk | 105 GB free of 475 GB (C:) | OK; Docker images and Ollama models need about 15 GB |
| **.NET SDK** | At M0, none: only the 8.0.21 runtimes (out of support since 2026-11-10) | **Resolved in M1:** SDK 10.0.405 installed per-user at `%USERPROFILE%\.dotnet` with the official `dotnet-install.ps1` (no admin rights). User `PATH` and `DOTNET_ROOT` were set. |
| Node.js / npm | 24.18.0 / 11.16.0 | OK (Node 24 is LTS) |
| pnpm | not installed | Not needed; npm is used (ADR-0009) |
| Git / GitHub CLI | 2.53.0 / 2.106.1, logged in as `shreya28` | OK |
| Docker / Compose | 29.9.2 / v5.6.1 | Installed, **but the Docker Desktop engine was not running.** Start it before M1 |
| psql | not installed | Not needed; Postgres runs in Docker |
| Ollama | not installed | Needed at AI-M4, not before |
| Azure CLI | not installed | Not needed: production runs on one server without Azure (ADR-0011) |
| Python | 3.14.6 | Not part of the runtime stack (ADR-0006) |

Existing code: **none.** `ClaudeProjects/ATLAS` is a new, empty repository, so there is no existing work to protect (Rule 2). The sibling projects NOVA and PORTFOLIO are separate repositories and stay untouched.

## 2. Verified versions to pin

### Backend (.NET)

| Component | Version | Notes |
|---|---|---|
| .NET runtime / SDK | **10.0.16 / 10.0.405** | LTS, supported until **2028-11-14**. .NET 11 (released Nov 2026) is STS, so the brief's choice of 10 LTS stands |
| EF Core | 10.0.16 | Stay on the 10.x line. EF Core 11.x is for .NET 11 |
| Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.4 | Supports NetTopologySuite (PostGIS) through `Npgsql.EntityFrameworkCore.PostgreSQL.NetTopologySuite` |
| Pgvector.EntityFrameworkCore | 0.3.0 | Added in AI-M7. The database image is built from `infrastructure/docker/postgres` (PostGIS image plus pgvector, 1.0.0 when built on 2026-12-23) |
| Microsoft.AspNetCore.OpenApi | 10.0.16 | Built-in OpenAPI document generation; UI through Scalar or Swagger UI |
| Aspire (AppHost / hosting packages) | 17.0.x | Version numbers are no longer tied to .NET. Compatibility with net10 is confirmed at M1 install. The default Postgres image is 18; **pin our own PostGIS image** |
| Microsoft.Extensions.AI | 11.1.0 | Provider-neutral `IChatClient` / `IEmbeddingGenerator` (works on net10) |
| Microsoft Agent Framework (`Microsoft.Agents.AI`) | not used | Planned, then replaced by a small runner of our own (ADR-0005, amendment) |
| FluentValidation | 12.2.0 | |
| Serilog.AspNetCore | 10.0.0 | Use the 10.x line that matches the runtime |
| xunit.v3 | 4.0.4 | |
| MetadataExtractor | 2.10.0 | Reads a photo's date and place (Apache-2.0) |
| FsCheck | 3.6.0 | Property-based tests (BSD-3-Clause); tests only |
| Testcontainers.PostgreSql | 4.17.0 | |

### Frontend (npm, latest stable)

| Package | Version | Notes |
|---|---|---|
| react / react-dom | 19.3.1 | |
| vite | 8.4.4 | |
| typescript | 7.1.2 | Native (Go) compiler. Check that the `@types/*` and ESLint toolchain is compatible at M1, and fall back to TS 6.x if needed |
| tailwindcss | 4.3.5 | CSS-first config (`@theme`), `@tailwindcss/vite` plugin |
| shadcn (CLI) | 4.24.1 | Components are copied into the repo and restyled to the Atlas tokens |
| motion | 15.0.3 | The current package name of Framer Motion (`framer-motion` is the same codebase) |
| react-router | 8.5.5 | Used in library/data mode, without the framework mode |
| @tanstack/react-query | 5.108.9 | |
| react-hook-form / zod | 7.94.0 / 4.6.7 | |
| maplibre-gl | 6.23.0 | ADR-0007 |
| @playwright/test | 1.66.1 | |

## 3. Deviations from the original brief (need your agreement)

| Brief said | Proposal | Why | ADR |
|---|---|---|---|
| Microsoft Semantic Kernel | **Microsoft.Extensions.AI** and our own bounded workflows (Agent Framework was planned; ADR-0005) | Microsoft names Agent Framework as the successor to Semantic Kernel and AutoGen. Semantic Kernel is in maintenance. M.E.AI gives one `IChatClient` interface for every provider | 0005 |
| LlamaIndex | **.NET retrieval pipeline** (Postgres full-text search + pgvector, hybrid with reciprocal-rank fusion) | LlamaIndex is Python/TS. Adding a second backend runtime for one pipeline would break the "no premature distribution" rule. The pipeline stays provider-independent as the brief requires | 0006 |
| FluentAssertions | **AwesomeAssertions** (Apache-2.0 fork, same API) | FluentAssertions v8 moved to a paid commercial licence | 0010 |
| CQRS (implied MediatR) | **Small in-house dispatcher**, no MediatR | MediatR moved to a commercial licence in 2025. Our needs are a handler interface plus pipeline behaviours (validation, logging, transactions) | 0004 |
| "Secure cookie auth" *and* "refresh-token rotation" | **HttpOnly SameSite cookie sessions** for the web app. Refresh-token rotation is added only if a mobile client is built | A browser SPA on the same site needs no tokens readable by JavaScript. The cookie ticket is renewed on a sliding window and invalidated through the security stamp | 0008 |
| Mapbox *or* Google Maps | **MapLibre GL JS + free vector tiles** (OpenFreeMap; MapTiler free tier optional). Mapbox stays a swappable option | No per-load billing, no card on file, and no key exposed in the frontend | 0007 |
| Terraform folder | **None.** One server with Docker Compose (ADR-0011) | There is no cloud account to describe in code | decided at M13 |

## 4. External API dependency assessment

All external calls go through a provider interface in the Infrastructure layer and are cached. Every response carries `source`, `retrievedAtUtc` and `isLive`, so stale data is never shown as live.

| Need | Default (free-first) | Alternative | Key needed | Notes / limits (verify at integration time) |
|---|---|---|---|---|
| Map tiles | OpenFreeMap vector tiles | MapTiler free, Mapbox | No (OpenFreeMap) | Attribution to OSM contributors is required |
| Geocoding | Photon (Komoot) or self-hosted Nominatim | MapTiler geocoding | No | The public Nominatim service allows 1 req/s and forbids bulk use, so **never call it from clients**. Proxy through the backend and cache |
| Routing / travel time | None: rough ranges from the straight-line distance | OpenRouteService (key), self-hosted OSRM | No | Decided at M11: the public OSRM servers are not for products |
| Distances | **PostGIS** `ST_Distance` on `geography` | n/a | No | Computed locally, no API needed |
| Weather | Open-Meteo, with attribution (CC BY 4.0) | OpenWeatherMap | No | The free tier is **non-commercial**, under 10,000 calls a day. Off unless `Weather:Enabled` is true. The paid plan is set with `Weather:BaseUrl` and `Weather:ApiKey` (a secret) (risk R7) |
| Currency rates | European Central Bank reference rates, read directly | exchangerate.host | No | Daily reference rates, not live trading rates. Labelled with their date |
| Country facts | REST Countries | n/a | No | Seeded and cached |
| Destination text and images | Wikipedia / Wikimedia Commons (licence and attribution stored per image) | Unsplash API (key, attribution and hot-linking rules) | No / Yes | Licence, author and source URL are stored with each image, so attribution is enforced |
| Flight status | **Deferred.** Free tiers (e.g. AviationStack) are tiny and restrictive | n/a | Yes | Feature flag OFF until a provider is chosen |
| Travel advisories / safety | Links to GOV.UK (Open Government Licence v3.0, list read once a day) and India's Ministry of External Affairs | n/a | No | Show the link, and the date where one is published. We do not write our own safety claims |
| Email | **Mailpit** container (dev) | Any SMTP server with TLS (prod) | Prod only | The operator chooses it; settings in `infrastructure/production/.env` |
| Object storage | **Azurite** (dev) | A folder on the server (prod, `Files:Path`) | Prod only | |
| LLMs | Gemini free tier → OpenRouter `:free` → Ollama → deterministic fallback | Grok (disabled by default) | Yes, except Ollama | See [AI_ARCHITECTURE.md](AI_ARCHITECTURE.md) §2 |
| Embeddings | Ollama `nomic-embed-text` (local) | Gemini embeddings | No (local) | Private content is embedded locally only |

### AI provider facts gathered on 2026-12-20 (unverified, recheck at integration)

These come mostly from third-party write-ups, and the sources conflict. Each AI milestone has to recheck them against the provider's own console before relying on them.

- **Gemini free tier.** Google's rate-limit page ties limits to the billing tier. Third-party readings show Flash models at about 5 RPM / 20 RPD and Flash-Lite at about 15 RPM / 500 RPD. **Free-tier prompts may be used to improve Google products and may be read by human reviewers.** This drives the privacy routing rule in AI_ARCHITECTURE §6.
- **OpenRouter `:free` models.** 20 RPM. 50 requests/day with less than $10 of lifetime credit purchases, 1,000/day with $10 or more. Resets at UTC midnight.
- **xAI Grok.** No confirmed permanent free API tier; the sources conflict. **Disabled by default.** Turned on only with a verified free allowance or a budget you approve.
- **Ollama.** Free and local. Limited by this machine's 15.6 GB RAM and integrated GPU.

## 5. Technical risks

| # | Risk | Impact | Mitigation |
|---|---|---|---|
| R1 | No .NET SDK installed | Blocked M1 | **Closed:** SDK 10.0.405 installed per-user in M1 |
| R2 | Docker engine not running | Blocks database work and Testcontainers | Start Docker Desktop. Integration tests skip with a clear message when Docker is missing, and never report a fake pass |
| R3 | 15.6 GB RAM | Slow dev loop once Ollama joins | Compose profiles (`core`, `ai`, `observability`). Ollama runs only when the `ai` profile is on, with ≤ 4B models |
| R4 | Free AI tiers are small and change often | AI features become rate-limited or unavailable | Quota tracking, circuit breakers, cache identical requests, fallback chain ending in deterministic output. The UI says when it is degraded |
| R5 | Free-tier LLMs may train on prompts | Privacy breach of user journals and documents | Data-classification routing. Private content goes to local models only, unless the user opts in (§6 of AI doc) |
| R6 | LLM hallucination (fake places, prices, bookings) | User trust | Structured output plus schema validation. Places are matched against our DB and geocoder. Prices are labelled as estimates. No booking actions exist |
| R7 | Licences of "free" data (Open-Meteo non-commercial, Nominatim policy, image licences) | Legal exposure at launch | Licence matrix above. Provider abstraction makes a swap a configuration change. Reviewed at M14, see "Licence review" below. **Open:** weather needs a paid plan before commercial use |
| R8 | Scope: 10 modules + 9 AI milestones | Quality slips if rushed | Strict milestone gates. Nothing is marked complete without recorded test evidence |
| R9 | TypeScript 7 (native compiler) is new | Lint and type tooling gaps | Validate at M1 and fall back to TS 6.x if the ecosystem is not ready |
| R10 | Multi-user concurrency (group editing, expense splits) | Lost updates, unbalanced settlements | Postgres `xmin` optimistic concurrency, decimal arithmetic, property-based tests for settlements (M7, M8) |
| R11 | Personal data (identity, location history, documents) | Privacy and regulatory exposure, e.g. India's DPDP Act 2023 | Data minimisation, per-user isolation tests, consent records, export and delete-account flows (M2, M10) |

### Licence review (M14, 2026-12-24)

Our own reading, not legal advice. It covers what Atlas uses today, not every alternative in the tables above.

| What | Licence | What it asks | Met |
|---|---|---|---|
| Places, countries, sights (Wikidata) | CC0 1.0 | Nothing; the source is shown anyway | Yes |
| Map (OpenFreeMap, OpenStreetMap data) | ODbL for the data | Credit to OpenStreetMap contributors | Yes, on every map. The tile service gives no guarantee of staying up |
| Weather (Open-Meteo) | CC BY 4.0; free service **non-commercial only** | Credit next to the data | Credit yes. **Off by default; a commercial launch needs the paid plan or another provider** |
| Exchange rates (European Central Bank) | Free reuse with the source named | Name the source | Yes |
| Travel advice (GOV.UK) | Open Government Licence v3.0 | Credit | Yes; we link and don't copy the advice |
| Destination descriptions | Written for Atlas | – | Editorial review is still open |
| Pictures of places | – | – | None are used |
| Common passwords (SecLists) | MIT | Keep the notice | Yes, beside the list |
| Website packages and fonts | MIT, ISC, BSD, Apache-2.0, 0BSD; OFL 1.1 for the fonts | Pass on the licence texts | Yes since M14: `/licences.txt` and `/font-licences.txt`, linked from the privacy page |
| Server packages | MIT, Apache-2.0, BSD, PostgreSQL | Notices when the software is given to others | Used on our own server only |

Atlas's own repository is public but has no licence file, so others may read the code and not reuse it.

## 6. Moderators and admins (M10, AI-M9)

There is no page or API that makes somebody a moderator, on purpose: a stolen session must not be able to. An operator with access to the database does it through the migration service, for an account whose email address is confirmed:

```
dotnet run --project src/Atlas.MigrationService -- --Moderators:Grant=somebody@example.com
dotnet run --project src/Atlas.MigrationService -- --Moderators:Revoke=somebody@example.com
```

Both sign that person out everywhere, so that the change counts at once. Moderators find the reports at `/moderation`, linked from the travel feed. Every decision is in the audit log.

An admin can do all of that and also sees the AI dashboard at `/admin/ai`, linked from the account menu. The rights are given and ended in the same way:

```
dotnet run --project src/Atlas.MigrationService -- --Admins:Grant=somebody@example.com
dotnet run --project src/Atlas.MigrationService -- --Admins:Revoke=somebody@example.com
```
