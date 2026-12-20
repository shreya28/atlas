# ADR-0006: Retrieval pipeline in .NET on PostgreSQL
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Context
The brief suggested LlamaIndex "or an equivalent". LlamaIndex is Python/TypeScript; using it would add a second backend runtime and a network hop.

## Decision
Implement ingestion, chunking, embedding (Ollama nomic-embed-text, 768-d), hybrid retrieval (Postgres tsvector + pgvector HNSW, reciprocal-rank fusion), optional rerank and source attribution in Atlas.AI/Retrieval, using Microsoft.Extensions.VectorData abstractions where they fit.

## Consequences
+ One runtime, transactional ownership filters in SQL, retrieval independent of any LLM.
- We build what LlamaIndex would give for free. Scope is kept to what the features need, and a Python sidecar can be revisited if evaluation shows a gap.
