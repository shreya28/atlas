# ADR-0005: Microsoft.Extensions.AI + Microsoft Agent Framework behind an AI Gateway
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Context
The brief named Semantic Kernel. Microsoft has positioned Microsoft Agent Framework as the successor to Semantic Kernel and AutoGen, and recommends Microsoft.Extensions.AI (IChatClient, IEmbeddingGenerator) as the provider abstraction. Verified packages: Microsoft.Extensions.AI 11.1.0, Microsoft.Agents.AI 1.29.0.

## Decision
Provider adapters implement IChatClient. Our own Gateway adds routing, quotas, fallback, privacy policy, validation and usage tracking. Agent Framework is used only for orchestrating agents (AI-M8).

## Consequences
+ Uses current, supported Microsoft APIs and keeps provider swaps cheap.
- A deviation from the brief, which needs explicit approval.
