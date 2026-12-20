# ADR-0004: In-house CQRS dispatcher (no MediatR)
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Context
MediatR moved to a commercial licence in 2025. What we need is small: handler interfaces and pipeline behaviours.

## Decision
ICommandHandler<TCommand,TResult> and IQueryHandler<TQuery,TResult>, resolved through DI, with decorator behaviours for logging, validation (FluentValidation), authorization and transaction. About 150 lines, fully tested.

## Consequences
+ No licence risk, no reflection magic, easy to debug.
- We maintain it (small).
