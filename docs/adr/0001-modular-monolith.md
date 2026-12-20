# ADR-0001: Modular monolith
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Context
Ten product modules, one small team, an early-stage product. The brief forbids premature microservices.

## Decision
A single ASP.NET Core host made of independent modules that communicate only through public contracts and outbox integration events.

## Consequences
+ One deploy, one database, simple transactions, cheap local dev.
+ A module can be extracted later because its boundaries are enforced by tests.
- Discipline needed: architecture tests must stay green.
