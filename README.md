# ATLAS

> *Your world. Your journeys. Your story.*

ATLAS is a travel platform for discovering destinations, planning trips with AI, travelling with friends, managing trip money, keeping travel memories and sharing with a travel community.

**Status:** in development. All milestones of the roadmap are built and tested; it isn't deployed anywhere. What was measured, and what is needed before real people use it, is in the final report in [docs/IMPLEMENTATION_STATUS.md](docs/IMPLEMENTATION_STATUS.md).

## Run it locally

Prerequisites: .NET SDK 10.0.405, Node 24, Docker Desktop.

```powershell
# Everything at once (Postgres, Azurite, Mailpit, API, web) with the Aspire dashboard:
dotnet run --project src/Atlas.AppHost

# Or piece by piece:
copy .env.example .env   # then set a local POSTGRES_PASSWORD
docker compose -f infrastructure/docker/compose.yaml --env-file .env up -d
cd frontend/atlas-web; npm install; npm run dev   # http://localhost:5173 (proxies /api to :5080)
```

Search by meaning needs [Ollama](https://ollama.com) with `ollama pull nomic-embed-text:v1.5`; without it, search compares words only. If your database container is older than AI-M7, add `--build` to the compose command once: the image now includes pgvector, and your data stays.

Tests: `dotnet test --solution Atlas.slnx` (needs Docker), `npm test`, `npx playwright test` (in `frontend/atlas-web`).

## Documentation

| Document | Purpose |
|---|---|
| [DEVELOPMENT_ROADMAP.md](docs/DEVELOPMENT_ROADMAP.md) | Every milestone, its scope and its checkpoint |
| [ARCHITECTURE.md](docs/ARCHITECTURE.md) | Modular monolith, layers, module boundaries, repository layout |
| [SECURITY_REVIEW.md](docs/SECURITY_REVIEW.md) | Our own review against OWASP ASVS 5.0 Level 1, time frames for updates, known limits |
| [SYSTEM_DESIGN.md](docs/SYSTEM_DESIGN.md) | Runtime view: auth, real-time, files, caching, background work, observability |
| [AI_ARCHITECTURE.md](docs/AI_ARCHITECTURE.md) | AI Gateway, provider routing and fallback, RAG, agents |
| [DATABASE_DESIGN.md](docs/DATABASE_DESIGN.md) | Schemas, entities, keys, indexes, PostGIS/pgvector usage |
| [ENVIRONMENT_AND_DEPENDENCIES.md](docs/ENVIRONMENT_AND_DEPENDENCIES.md) | Machine assessment, verified versions, external APIs, risks |
| [CONVENTIONS.md](docs/CONVENTIONS.md) | Coding, git, API and UI conventions |
| [TESTING_STRATEGY.md](docs/TESTING_STRATEGY.md) | Test pyramid and what each milestone has to prove |
| [API_DOCUMENTATION.md](docs/API_DOCUMENTATION.md) | API conventions; endpoints are added milestone by milestone |
| [IMPLEMENTATION_STATUS.md](docs/IMPLEMENTATION_STATUS.md) | What is done, verified and pending |
| [adr/](docs/adr/) | Architecture Decision Records |
| [CHANGELOG.md](CHANGELOG.md) | Change history |

## Stack (summary)

.NET 10 LTS · ASP.NET Core · EF Core 10 · PostgreSQL 18 + PostGIS + pgvector · SignalR · Microsoft.Extensions.AI · React 19 + TypeScript + Vite + Tailwind v4 + shadcn/ui + Motion · MapLibre GL · Docker · .NET Aspire · GitHub Actions.

Each choice is explained, and the places where it differs from the original brief, in [ENVIRONMENT_AND_DEPENDENCIES.md](docs/ENVIRONMENT_AND_DEPENDENCIES.md) and the ADRs.

## Principle

> Build deliberately. Verify continuously. Never compromise product quality for development speed.
