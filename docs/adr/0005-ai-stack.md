# ADR-0005: Microsoft.Extensions.AI + Microsoft Agent Framework behind an AI Gateway
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Context
The brief named Semantic Kernel. Microsoft has positioned Microsoft Agent Framework as the successor to Semantic Kernel and AutoGen, and recommends Microsoft.Extensions.AI (IChatClient, IEmbeddingGenerator) as the provider abstraction. Verified packages: Microsoft.Extensions.AI 11.1.0, Microsoft.Agents.AI 1.29.0.

## Decision
Provider adapters implement IChatClient. Our own Gateway adds routing, quotas, fallback, privacy policy, validation and usage tracking. Agent Framework is used only for orchestrating agents (AI-M8).

## Consequences
+ Uses current, supported Microsoft APIs and keeps provider swaps cheap.
- A deviation from the brief, which needs explicit approval.

## Amendment (AI-M8, 2026-12-23): no Agent Framework
Agents are fixed workflows on a small runner of our own (`WorkflowRun`, `ToolBox`). Microsoft Agent Framework isn't used, and the package was never added.

- Our two workflows have a known order of steps. A framework is worth its weight when a model decides the order.
- Its agents talk to an `IChatClient` and use a provider's own tool calls. Ours must go through the gateway, which decides on consent, privacy, routing and fallback, and which works with free models that don't all offer tool calls. The AI therefore names its look-ups in the structured answer.
- The limits are the point of the milestone, and here they are about a hundred lines that the tests cover directly.

Look at it again if we need long-running agents, hand-overs between agents, or runs that continue after a restart.
