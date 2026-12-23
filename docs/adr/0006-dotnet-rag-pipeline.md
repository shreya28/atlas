# ADR-0006: Retrieval pipeline in .NET on PostgreSQL
Status: Accepted, amended 2026-12-23 (AI-M7) · Date: 2026-12-20

## Context
The brief suggested LlamaIndex "or an equivalent". LlamaIndex is Python/TypeScript; using it would add a second backend runtime and a network hop.

## Decision
Implement ingestion, chunking, embedding (Ollama nomic-embed-text, 768-d), hybrid retrieval (Postgres tsvector + pgvector HNSW, reciprocal-rank fusion), optional rerank and source attribution in Atlas.AI/Retrieval, using Microsoft.Extensions.VectorData abstractions where they fit.

## Consequences
+ One runtime, transactional ownership filters in SQL, retrieval independent of any LLM.
- We build what LlamaIndex would give for free. Scope is kept to what the features need, and a Python sidecar can be revisited if evaluation shows a gap.

## Amendment (AI-M7, 2026-12-23)
- **No HNSW index.** Rows are filtered by owner before ranking, so an exact comparison is fast enough and never misses a passage. An approximate index filters afterwards and can.
- **No Microsoft.Extensions.VectorData.** The search is one SQL statement that joins ownership, words and vectors; the abstraction can't express it.
- **Vectors in a table of their own**, keyed by passage and model, so that a model can be replaced without a gap.
- **Reranking and context assembly** move to AI-M8, their first user. There, sights are ordered by interests and grouped by area without a model, and look-ups carry source ids (AI_ARCHITECTURE, section 8).
