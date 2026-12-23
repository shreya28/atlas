# ATLAS AI Architecture

All AI traffic goes through **one AI Gateway** (`src/Atlas.AI`). Business modules and agents depend only on `Atlas.AI.Contracts`. They never reference a provider SDK, model name or API key.

## 1. Layers

```mermaid
flowchart TB
  subgraph Callers
    PL[Planner module]
    EXP[Expenses insights]
    MEMS[Memories summaries]
  end
  ORC[Agent Orchestrator<br/>Microsoft Agent Framework]
  subgraph GW["AI Gateway (Atlas.AI)"]
    API[IAiGateway<br/>CompleteStructured / Chat / Embed]
    POL[Policy: data class, consent, task → capability]
    RT[Router: registry + health + quota → ordered candidate list]
    RES[Resilience: timeout · retry w/ backoff · circuit breaker · dedup]
    VAL[Structured-output validator<br/>JSON schema + domain checks + repair-once]
    USE[Usage tracking + metrics]
    FB[Deterministic fallback]
  end
  subgraph Providers["Provider adapters (IChatClient / IEmbeddingGenerator)"]
    GEM[Gemini]
    OR[OpenRouter :free]
    OLL[Ollama local]
    GRK[Grok — disabled by default]
  end
  RAG[Retrieval pipeline<br/>Postgres FTS + pgvector]
  Callers --> ORC --> API
  Callers --> API
  API --> POL --> RT --> RES --> Providers
  RES -->|all candidates failed| FB
  Providers --> VAL --> USE
  ORC --> RAG
```

## 2. Provider adapters (AI-M2…M5)

Each adapter implements `Microsoft.Extensions.AI.IChatClient` (and `IEmbeddingGenerator` where supported), and maps provider errors to one **error taxonomy**:

| Category | Examples | Retry? | Router action |
|---|---|---|---|
| `Transient` | 5xx, timeouts, connection reset | Yes, ≤ 2 with exponential backoff + jitter, same provider | then fall through to the next provider |
| `RateLimited` | 429 with `Retry-After` | No retry now | mark the provider cooling-down until `Retry-After`, next provider |
| `QuotaExhausted` | daily cap reached | **Never** | pause for as long as the provider says (1 h if it does not say, 24 h at most), next provider |
| `InvalidRequest` | 400, schema rejected, context too long | **Never** | try a provider whose model has a larger context *only* for context-length errors; otherwise fail fast |
| `Auth` | 401/403 | Never | disable the provider and raise an admin alert |
| `ContentFiltered` | safety block | Never | return a user-safe message; no fallback that would get around the safety block |
| `MalformedOutput` | invalid JSON / schema mismatch | One "repair" re-prompt on the same model | then next provider |

Configuration lives in `src/AI/Atlas.AI/ai.json`, which is copied next to the API and the migration service. Environment variables and user secrets override it, so changes need no code change. As built in AI-M1:

```jsonc
"Ai": {
  "Providers": {
    "Gemini":     { "Enabled": true,  "FreeModelsOnly": true },
    "OpenRouter": { "Enabled": true,  "FreeModelsOnly": true, "SharedQuota": true, "RequestsPerMinute": 20, "RequestsPerDay": 50 },
    "Ollama":     { "Enabled": true,  "IsLocal": true, "Endpoint": "http://127.0.0.1:11434", "ChatTimeoutSeconds": 120, "EmbeddingTimeoutSeconds": 30 },
    "Grok":       { "Enabled": false, "RequiresBudget": true, "MonthlyBudgetUsd": 0, "FreeAllowanceVerified": false }
  },
  "Routing": {
    "itinerary.generate": ["Gemini", "OpenRouter", "Ollama"],
    "itinerary.edit":     ["Gemini", "OpenRouter", "Ollama"],
    "summarise.private":  ["Ollama"],
    "classify.report":    ["Gemini", "OpenRouter", "Ollama"],
    "embed":              ["Ollama"]
  },
  "Models": [],
  "Timeouts": { "ChatSeconds": 30, "EmbeddingSeconds": 10, "OverallSeconds": 60 }
}
```

Keys are never written in any file in the repository. Locally, the person who owns the key sets it as a user secret on the API project, for example `dotnet user-secrets set "Ai:Providers:Gemini:ApiKey" <key> --project src/Atlas.Api`. In production it comes from Key Vault, or the environment variable `Ai__Providers__Gemini__ApiKey`. A cloud provider without a key is skipped, not an error.

**Grok guard:** the router (AI-M1) skips any `RequiresBudget` provider unless `Enabled=true` **and** (a verified free allowance flag **or** `MonthlyBudgetUsd > 0`). The Grok adapter (AI-M5) adds a second guard of its own: every call must first fit in `MonthlyBudgetUsd`, counted in `ai.provider_spend`. See docs/IMPLEMENTATION_STATUS.md, "AI-M5 verification log".

**Gemini (AI-M2, as built):** REST `generateContent` on `v1beta`, with the key in the `x-goog-api-key` header. Its own HTTP client, without the app-wide retry handler. Structured output uses `responseJsonSchema`. No embeddings. The full error mapping and the reasons for these choices are in docs/IMPLEMENTATION_STATUS.md, "AI-M2 verification log".

**OpenRouter (AI-M3, as built):** `api/v1/chat/completions` with a Bearer key and no referer, using free (`:free`) models only. A model without `:free` is refused at start-up and again before sending. Every request carries a zero `max_price` and `data_collection: "deny"`. No embeddings. Details are in docs/IMPLEMENTATION_STATUS.md, "AI-M3 verification log".

**Ollama (AI-M4, as built):** native `/api/chat` and `/api/embed`, no key. Ollama's cloud models are refused at start-up and before every request, because they would send local-only data off the machine. Redirects and proxies are off. Over-long text is refused, never cut. Details are in docs/IMPLEMENTATION_STATUS.md, "AI-M4 verification log".

## 3. Model capability registry (AI-M1)

A table plus a config seed (`ai.model_registry`) with: provider, model id, context window, structured output (native JSON schema / JSON mode / none), function calling, vision, embeddings (with dimension), free-tier eligible, known limits (RPM/RPD/TPM), status (`Active | Degraded | Disabled | Deprecated`), last verified date.

The router selects by **task requirements**. For example, `itinerary.generate` needs structured output and ≥ 32k context, `classify.report` needs a cheap fast model, and `embed` needs embeddings of dimension 768. It then orders the candidates by the configured priority → health → remaining quota. A model whose status was last verified more than 30 days ago is flagged on the admin dashboard.

**As built (AI-M1):** the table is kept in line with `Ai:Models` in `src/AI/Atlas.AI/ai.json` and is cached for one minute. Ordering is currently configured priority, then Active before Degraded; health and quota join in AI-M6. The registry ships with no models: each adapter milestone adds its own, checked against the provider's documentation. Every provider exclusion has a recorded reason (`Disabled`, `MissingCredentials`, `NeedsBudget`, `NoAdapter`, `Policy`, `NoSuitableModel`), which the admin view (AI-M9) will show. See docs/IMPLEMENTATION_STATUS.md, "AI-M1 verification log", for the decisions taken.

## 4. Routing, fallback and resilience (AI-M6)

This section is the design. What was built, with the exact limits and the differences (one retry for the last candidate only, health kept in memory, no cache of finished answers, non-AI fallback left to M6), is in docs/IMPLEMENTATION_STATUS.md, "AI-M6 verification log".

```
for candidate in router.Candidates(task):          # excludes: disabled, circuit-open, quota-exhausted, cooling-down,
    try: result = resilience.Execute(candidate)     #           data-class not allowed for provider
         validated = validator.Validate(result)
         record(success); return validated
    catch Transient/Malformed after retries: record(failure); continue
    catch RateLimited/QuotaExhausted: mark(candidate); continue
    catch InvalidRequest/Auth/ContentFiltered: record; return failure   # do not fall through
return deterministicFallback(task)   # e.g. template itinerary from curated DB data, clearly labelled
```

- Circuit breaker per provider+model: opens after 5 failures in 60 s, half-open after 30 s.
- Per-call timeouts: 30 s for chat, 10 s for embeddings, plus an overall budget per user request (e.g. 60 s), so fallback chains cannot run on forever.
- **Dedup:** identical in-flight requests (same hash) share one upstream call. Completed deterministic tasks are cached.
- **Tool calls are never retried** unless the tool is marked idempotent. Consequential tools (anything that writes user data) require user confirmation through the UI before execution.
- Every response carries `provider`, `model`, `wasFallback`, `isDeterministicFallback` and `latencyMs`, so the UI can show "Generated with a local model (cloud AI is busy)".

## 5. Structured outputs and trust

**As built (M6):** the planner module turns every AI answer into its own checked itinerary before anyone sees it. An edit comes back as operations (add, replace, remove, move, title), the server applies them, and the list of changes is computed from the two versions, never taken from the AI. Item costs are estimates; the total is added up by the server. Only an item naming a catalogue sight is marked verified. See docs/IMPLEMENTATION_STATUS.md, "M6 verification log".
- Itineraries are generated against a versioned JSON schema (`ItineraryV1`) that is shared with the frontend.
- Validation in three layers: (1) JSON schema; (2) domain rules (dates inside the trip, days contiguous, budget is a non-negative decimal with a currency); (3) **grounding**: each place is matched to our Destinations DB or the geocoder. Unmatched places are kept but flagged "unverified".
- Costs are always labelled *estimate*, with a currency and a basis. The planner has **no booking tools**, so the model cannot produce a "confirmation".
- **Conversational editing:** the model receives the current itinerary plus the instruction and returns a **JSON patch-like list of operations** (`replaceActivities(day 2, …)`, `scaleBudget(0.8)`) against stable item IDs. We apply, validate and diff, and the user sees the changes highlighted before saving. Untouched days stay byte-identical.
- Users can always edit the itinerary manually. The AI version history is kept (`GeneratedItinerary` revisions).

## 6. Data classification and privacy routing

| Class | Examples | Allowed providers |
|---|---|---|
| `Public` | destination descriptions, public guides | any enabled |
| `UserContent-Low` | trip preferences, dates, budget, destination names | any enabled *after* the planner shows a one-time AI processing notice |
| `UserContent-Private` | journal text, travel documents, photos, other members' data | **Ollama/local only**, unless the user gives explicit per-feature consent to cloud processing |

The reason: free tiers (Gemini free in particular) may use prompts to improve products and allow human review. The policy step enforces this. A request whose class is not allowed for any healthy provider degrades to a deterministic fallback; it is never silently sent to the cloud.

**Prompt-injection defence:** retrieved and user-generated text is wrapped in delimited, labelled "untrusted data" blocks. The system prompt states that such content is data and not instructions. Tool permissions are allow-listed per agent. Outputs pass schema validation before anything acts on them. Injection test cases are part of the evaluation suite.

## 7. Retrieval (RAG), independent of the LLM (AI-M7, ADR-0006)

As built. It serves two features: "Search your memories" (one's own journal entries, captions and places) and "Places that may fit" on the Destinations page.

**Indexing.** A module implements `ISearchSource` for its own things and reports changes through `ISearchIndex.Changed`. `SearchWorker` applies them at once, and compares everything at start-up and every `Ai:Search:CheckHours` (6), so a missed change heals itself. Texts are split into passages of about 500 tokens with 15% overlap, at headings, paragraphs and sentences, and stored with a word index and a vector.

**Searching.** One SQL statement first narrows everything to the owner and the source, then ranks it twice, by words (PostgreSQL full text) and by meaning (cosine distance), and merges both lists by reciprocal-rank fusion (k = 60, 50 per list). The module then reads the results again from its own tables, with its own owner check: the index decides the order, never what may be seen.

- **Private text stays here.** All embedding is `UserContentPrivate`, so only the local model (`nomic-embed-text:v1.5`, 768 dimensions) can do it. Without it, search works by words alone and says so.
- **Deleting.** Deleting an item or an account removes it from the index in the same request. Database locks stop a worker that is busy with the same item from writing it back.
- **Changing the model.** Vectors belong to a model and those of different models are never compared. New ones are made beside the old, the search uses whichever covers more, and the old go when none are missing.
- **Limits of distance.** A memory counts as related up to a cosine distance of 0.45 and within 0.08 of the best one. Suggestions of places go to 0.53, and the page says that they *may* fit. Both numbers were measured, not guessed; they belong to this model and must be measured again with another.
- **No vector index (HNSW), on purpose.** The owner filter leaves at most a few thousand passages, and an exact comparison of those can't miss one. Add an index if published texts become very many.
- **Languages.** The model is mainly for English, and so is the word index's handling of endings. Text in other languages is found by its exact words.
- **Quality.** `SearchTests.Golden_set*`: 32 invented memories and 32 questions. `ollama.yml` runs it with the real model whenever AI code changes, and it fails below recall@5 0.90 or MRR 0.85.
- **Left for AI-M8,** which will be the first to use them: reranking, and assembling context with source IDs for a language model.

## 8. Agents (AI-M8)

Built on Microsoft Agent Framework. Each agent has a contract:

| Agent | Responsibility | Tools (allow-list) | Limits |
|---|---|---|---|
| Travel Planner | draft and edit itineraries | search destinations, get attractions, weather outlook, cost estimates | ≤ 6 tool calls, 45 s |
| Destination Research | facts about a place, with sources | RAG search, destination DB | read-only |
| Budget Intelligence | estimates and spending insights | FX rates, expense aggregates (own trips only) | read-only |
| Route Optimisation | order stops, travel times | PostGIS distance, routing provider | read-only |
| Weather Intelligence | forecast and seasonality notes | weather provider | read-only |
| Accommodation Discovery | area and style suggestions (no booking) | destination DB, RAG | read-only |
| Travel Assistant | Q&A about the user's trip | trip read model (membership-checked) | read-only |
| Memory | summarise journals, "search my memories" | own journal RAG, **local models only** | read-only |
| Group Planning | merge member preferences and votes into proposals | trip votes and preferences | proposes; writes need confirmation |

The orchestrator runs a **bounded plan**: a fixed workflow per task (sequential, or parallel fan-out such as weather + research + budget at the same time), not open-ended agent-to-agent chat. Maximum depth 2, no agent may call itself, and global step and time budgets apply.

## 9. Observability & evaluation (AI-M9)

- Every call is recorded in `ai.usage_records`: timestamp, task, agent, provider, model, outcome category, latency, input/output tokens, estimated cost (0 for free tiers), wasFallback, hashed user ID. **No prompt or response bodies are stored by default.** A debug-sampling mode stores redacted bodies for admins only, for 7 days.
- **Admin dashboard** (`AdminOnly` policy): totals, by provider/model/agent, success/failure, fallback events, latency percentiles, tokens, cost estimates, quota remaining, model status, RAG recall@k, agent eval scores. Filters by date, provider, model and agent.
- Evaluation harness: scenario fixtures (solo / family with kids / tight budget / multi-city / adversarial prompt injection) scored by schema validity, grounding rate, constraint satisfaction (budget, dates, kid-friendly tags) and latency. Runs nightly against live providers when keys exist, and in CI against recorded responses.

## 10. AI milestone gates

| Milestone | Must be proven by automated tests |
|---|---|
| AI-M1 | Contracts, registry, config binding, policy engine. A fake provider is routed correctly |
| AI-M2 | Gemini adapter: real call (when a key is present) + recorded-response tests for 200 / 429 / quota / 5xx / malformed |
| AI-M3 | OpenRouter `:free` adapter, same matrix; free-only guard prevents paid models |
| AI-M4 | Ollama adapter + embeddings against a real container (Testcontainers) |
| AI-M5 | Grok adapter exists but **stays disabled** without budget/allowance; the guard is tested |
| AI-M6 | Fault-injection tests: timeout, 429, quota, malformed, total outage → each falls back correctly, no retries on permanent errors, circuit opens and closes |
| AI-M7 | Ingestion, hybrid retrieval, isolation (user B never retrieves A's private chunks), re-embed, recall@k baseline |
| AI-M8 | Orchestrated planner end to end; limits enforced; consequential tool requires confirmation |
| AI-M9 | Dashboard numbers reconcile with `usage_records`; admin-only access tested |

How these interleave with the product milestones is in [DEVELOPMENT_ROADMAP.md](DEVELOPMENT_ROADMAP.md).
