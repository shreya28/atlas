# Implementation Status

_Last updated: 2026-12-20_

| Milestone | Status | Evidence |
|---|---|---|
| M0 Discovery & architecture | ✅ Deliverables complete · ⏸ **awaiting approval** | Docs + 10 ADRs in `docs/`; environment checked with live commands; versions from the NuGet/npm registries and Microsoft release metadata |
| M1 Foundation & design system | ⏳ Not started | Blocked on: approval, .NET SDK install, Docker engine running |
| M2 – M14, AI-M1 – AI-M9 | ⏳ Not started | – |

## M0 verification log

- Repository: new and empty, so there is no existing code to preserve.
- Toolchain checked: Node 24.18.0, npm 11.16.0, Git 2.53.0, gh 2.106.1 (authenticated), Docker 29.9.2 / Compose v5.6.1 (engine not running), Python 3.14.6.
- Missing: .NET SDK (only the 8.0.21 runtimes are present, out of support), Ollama, Azure CLI, psql (not needed).
- No application code written, so there are no builds or tests to run at this milestone. That is expected for M0.

## Open decisions for the product owner

1. Approve the stack deviations (ENVIRONMENT_AND_DEPENDENCIES §3): Agent Framework instead of Semantic Kernel, a .NET RAG pipeline instead of LlamaIndex, AwesomeAssertions instead of FluentAssertions, no MediatR, cookie sessions instead of refresh tokens for the web client, MapLibre.
2. OK to install the .NET SDK 10.0.405 via winget at the start of M1.
3. API keys for Gemini and OpenRouter are needed only at AI-M2/M3, not before.
