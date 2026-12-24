# ADR-0011: One server with Docker, no cloud services

**Status:** accepted (M13, December 2026). Replaces the Azure plan in the original system design.

## Context

The plan was Azure Container Apps with managed PostgreSQL, Redis, Blob Storage and Key Vault. That costs money every month before there is a single visitor, and the project owner chose not to use it. Atlas is a modular monolith, whose load at the start one small server can carry.

## Decision

Everything runs as ordinary Docker containers on one Linux server, with one command file (`infrastructure/production/atlas`). Any host will do.

| Planned | Now |
|---|---|
| Container Apps | Docker Compose; Caddy serves the website, forwards to the API and gets its own HTTPS certificate |
| Managed PostgreSQL | The same PostgreSQL image as in development. The API uses an account that can't change tables |
| Blob Storage | A folder on the server (`Files:Path`). `IFileStore` keeps blob storage as the alternative, still used in development and the tests |
| Redis | Nothing. No code used it: with one API process, live updates, request limits and caches can stay in its memory |
| Key Vault | An `.env` file only the operator can read, and a certificate that encrypts the session keys in the database |
| Azure Monitor | Prometheus, Alertmanager (email) and node-exporter |
| Automated backups | A nightly encrypted file, with commands to check and restore it |

## Consequences

- One API process only. Before a second is started, SignalR needs a backplane, and presence, request limits and the AI providers' limits need a shared store. This is written down rather than built, because nothing could use it today.
- An update interrupts Atlas for as long as the API takes to start. The browser reconnects by itself.
- If the server is lost, everything since the last copied backup is lost with it: up to a day. Managed PostgreSQL would lose minutes. Before Atlas holds data people can't do without, revisit this (continuous archiving, or a managed database).
- Grafana is left out to save memory. Prometheus shows graphs of its own, and Grafana can be added beside it.
- The operator updates the server and Docker, which Azure would have done.
